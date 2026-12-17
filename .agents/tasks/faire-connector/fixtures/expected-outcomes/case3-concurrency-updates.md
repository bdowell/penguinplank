# Case 3: Concurrency Control and Planning Updates

## Scenario
1. Initial sync: Order ORDER-CONC-01 (Qty: 5, Ship: 2026-12-25, State: OPEN)
2. Trigger overlapping syncs (manual refresh + scheduled sync)
3. Verify concurrency guard: only one sync runs
4. Second sync: Quantity reduced (5→3), ship date changed (12-25→12-22)
5. Verify planning updates: quantity and ship date reflected
6. Third sync: Order cancelled (State: CANCELLED)
7. Verify cancelled order removed from planning

## Expected Concurrency Behavior

### Synchronization Gate Pattern

**Implementation Options:**

**Option A: Semaphore Guard**
```csharp
private readonly SemaphoreSlim _syncGate = new(1, 1);

public async Task SyncAsync(CancellationToken ct)
{
    if (!await _syncGate.WaitAsync(0, ct))
    {
        _logger.LogInformation("Sync already in progress, skipping");
        return;
    }
    
    try
    {
        // Perform sync
    }
    finally
    {
        _syncGate.Release();
    }
}
```

**Option B: Database Lock**
```sql
-- Acquire exclusive lock on FaireOrderSyncStates row
SELECT * FROM FaireOrderSyncStates WITH (UPDLOCK, ROWLOCK) WHERE Id = @id;
-- If another sync holds lock, this blocks or times out
```

**Recommended:** Option A (Semaphore) for in-process concurrency  
**Document:** Which pattern is implemented

### Expected Log Output (Overlapping Syncs)

**First Task (Manual Refresh):**
```
[Information] Manual Faire order refresh started
[Information] Fetched page 1: 1 order
[Information] Faire order sync completed: 1 order processed
```

**Second Task (Scheduled Sync):**
```
[Information] Scheduled Faire order sync triggered
[Information] Sync already in progress, skipping
[Information] Scheduled sync deferred
```

OR if blocking:
```
[Information] Scheduled Faire order sync triggered
[Information] Waiting for active sync to complete...
[Information] Acquired sync lock, starting sync
[Information] Fetched page 1: 1 order
```

**Key Assertion:**
- ✓ Only one "Fetched page" log entry appears (or second appears after first completes)
- ✓ No race conditions: database writes are serialized

## Expected State After Initial Sync

### FaireOrders Table

```sql
SELECT 
    OrderNumber,
    OrderDate,
    ShipDate,
    RetailerName,
    ShippedAtUtc
FROM FaireOrders
WHERE OrderNumber = 'ORDER-CONC-01';
```

**Expected Result (1 row):**
| OrderNumber | OrderDate | ShipDate | RetailerName | ShippedAtUtc |
|-------------|-----------|----------|--------------|--------------|
| ORDER-CONC-01 | 2026-12-16 | 2026-12-25 | Concurrent Test Retailer | NULL |

### FaireOrderLines Table

```sql
SELECT Sku, Quantity FROM FaireOrderLines WHERE FaireOrderId = @orderId;
```

**Expected Result (1 row):**
| Sku | Quantity |
|-----|----------|
| PROD-A | 5 |

### Order Planning (GET /api/faire/orders/deadlines)

**Expected:**
```json
{
  "orderId": "{guid}",
  "channel": "Faire",
  "orderNumber": "ORDER-CONC-01",
  "retailerName": "Concurrent Test Retailer",
  "shipDate": "2026-12-25",
  "orderedUnits": 5
}
```

## Expected State After Quantity/Ship-Date Update

### FaireOrders Table

```sql
SELECT 
    OrderNumber,
    ShipDate,
    Version
FROM FaireOrders
WHERE OrderNumber = 'ORDER-CONC-01';
```

**Expected Result:**
| OrderNumber | ShipDate | Version |
|-------------|----------|---------|
| ORDER-CONC-01 | 2026-12-22 | {incremented} |

**Key Assertions:**
- ✓ ShipDate updated: 2026-12-25 → 2026-12-22 (3 days earlier)
- ✓ Version incremented (optimistic concurrency)

### FaireOrderLines Table

```sql
SELECT Sku, Quantity FROM FaireOrderLines WHERE FaireOrderId = @orderId;
```

**Expected Result:**
| Sku | Quantity |
|-----|----------|
| PROD-A | 3 |

**Key Assertion:**
- ✓ Quantity reduced: 5 → 3

### Order Planning Updates

**GET /api/faire/orders/deadlines:**
```json
{
  "orderId": "{guid}",
  "channel": "Faire",
  "orderNumber": "ORDER-CONC-01",
  "retailerName": "Concurrent Test Retailer",
  "shipDate": "2026-12-22",
  "orderedUnits": 3
}
```

**Key Assertions:**
- ✓ shipDate: 2026-12-22 (updated from 2026-12-25)
- ✓ orderedUnits: 3 (reduced from 5)

### Remaining Demand Query

```sql
SELECT 
    pv.Sku,
    SUM(fol.Quantity) AS FaireDemand
FROM FaireOrderLines fol
INNER JOIN FaireOrders fo ON fol.FaireOrderId = fo.Id
INNER JOIN ProductVariants pv ON fol.VariantId = pv.Id
WHERE fo.ShippedAtUtc IS NULL
  AND fo.OrderNumber = 'ORDER-CONC-01'
GROUP BY pv.Sku;
```

**Expected Result:**
| Sku | FaireDemand |
|-----|-------------|
| PROD-A | 3 |

**Previous Demand:** 5 units  
**New Demand:** 3 units  
**Delta:** -2 units (demand reduced by 2)

### Orders Screen Impact

**"Overdue" Filter (if ShipDate < today):**
- If original ship date (2026-12-25) was not overdue but new date (2026-12-22) is overdue, order now appears in "Overdue" filter
- Verify filter logic correctly reflects updated ShipDate

**"Due Today" Count:**
- If new ship date matches today's date, order appears in "Due today" count
- Verify counts update dynamically

## Expected State After Cancellation

### FaireOrders Table

```sql
SELECT 
    OrderNumber,
    ShippedAtUtc,
    -- Or: State column if added
FROM FaireOrders
WHERE OrderNumber = 'ORDER-CONC-01';
```

**Expected Result (depends on implementation):**

**Option A: ShippedAtUtc Set (Treat Cancelled as Closed)**
| OrderNumber | ShippedAtUtc |
|-------------|--------------|
| ORDER-CONC-01 | {cancellation-time} |

**Option B: State Column (Explicit Cancelled State)**
| OrderNumber | State | ShippedAtUtc |
|-------------|-------|--------------|
| ORDER-CONC-01 | Cancelled | NULL |

**Recommended:** Option B (explicit state) for clarity  
**Document:** Which approach is implemented

### Order Planning (GET /api/faire/orders/deadlines)

```sql
SELECT COUNT(*) FROM 
(
  -- ListOpenDeadlinesAsync query
  SELECT * FROM FaireOrders WHERE ShippedAtUtc IS NULL
  -- OR: WHERE State NOT IN ('Shipped', 'Cancelled')
) AS OpenOrders
WHERE OrderNumber = 'ORDER-CONC-01';
-- Expected: 0 (cancelled orders excluded from open deadlines)
```

**Key Assertion:**
- ✓ Cancelled order does NOT appear in open deadlines list
- ✓ No demand contribution from cancelled order

### Remaining Demand After Cancellation

```sql
SELECT 
    pv.Sku,
    SUM(fol.Quantity) AS FaireDemand
FROM FaireOrderLines fol
INNER JOIN FaireOrders fo ON fol.FaireOrderId = fo.Id
INNER JOIN ProductVariants pv ON fol.VariantId = pv.Id
WHERE fo.ShippedAtUtc IS NULL
  -- OR: WHERE fo.State NOT IN ('Shipped', 'Cancelled')
  AND pv.Sku = 'PROD-A'
GROUP BY pv.Sku;
```

**Expected Result:**
- ORDER-CONC-01 no longer contributes 3 units to PROD-A demand
- If ORDER-CONC-01 was the only open Faire order for PROD-A, result is empty (0 demand)

### Orders Screen After Cancellation

**Open Orders Count:**
- Decremented by 1 (ORDER-CONC-01 no longer counted)

**Order Visible:**
- Cancelled orders may appear in "All" view but marked as Cancelled
- OR: Cancelled orders hidden from default view, visible only with "Show Cancelled" filter

**Needs Attention Badge:**
- If cancellation triggers "needs attention" (unexpected cancellation), order may show warning badge
- Document: Whether cancellations trigger attention flags

## Verification SQL Queries

### 1. Concurrency Test (requires concurrent execution)
```csharp
// Start two syncs simultaneously
var task1 = faireOrderSync.SyncAsync(cts.Token);
var task2 = faireOrderSync.SyncAsync(cts.Token);
await Task.WhenAll(task1, task2);

// Verify only one sync executed (check logs or sync state update count)
```

### 2. Quantity Update Check
```sql
SELECT Quantity FROM FaireOrderLines fol
INNER JOIN FaireOrders fo ON fol.FaireOrderId = fo.Id
WHERE fo.OrderNumber = 'ORDER-CONC-01' AND fol.Sku = 'PROD-A';
-- Expected: 3 (updated from 5)
```

### 3. Ship Date Update Check
```sql
SELECT ShipDate FROM FaireOrders WHERE OrderNumber = 'ORDER-CONC-01';
-- Expected: 2026-12-22 (updated from 2026-12-25)
```

### 4. Cancelled Order Exclusion Check
```sql
SELECT COUNT(*) FROM FaireOrders
WHERE OrderNumber = 'ORDER-CONC-01'
  AND ShippedAtUtc IS NULL;
-- Expected: 0 (if ShippedAtUtc set on cancellation)
-- OR: Check State column if implemented
```

### 5. Planning Demand Accuracy Check
```sql
-- After quantity reduction (5→3)
SELECT SUM(fol.Quantity) AS TotalDemand
FROM FaireOrderLines fol
INNER JOIN FaireOrders fo ON fol.FaireOrderId = fo.Id
WHERE fo.OrderNumber = 'ORDER-CONC-01' AND fo.ShippedAtUtc IS NULL;
-- Expected: 3

-- After cancellation
-- Expected: 0 or NULL (order no longer open)
```

## Test Implementation Notes

1. **Initial Sync:** Inject `order-concurrency-initial.json` (Qty: 5, Ship: 12-25)
2. **Concurrent Trigger:** Start two sync tasks simultaneously, verify gate works
3. **Update Sync:** Inject `order-concurrency-updated.json` (Qty: 3, Ship: 12-22)
4. **Verify Updates:** Query FaireOrders and FaireOrderLines, assert changes
5. **Cancellation Sync:** Inject `order-concurrency-cancelled.json` (State: CANCELLED)
6. **Verify Removal:** Query ListOpenDeadlinesAsync, assert ORDER-CONC-01 absent

## Success Criteria

✓ Only one sync executes at a time (concurrency guard works)  
✓ Quantity reduction (5→3) reflected in FaireOrderLines  
✓ Ship date change (12-25→12-22) reflected in FaireOrders  
✓ Planning API returns updated ship date and quantity  
✓ Remaining demand calculation uses updated quantity  
✓ Cancelled order excluded from open deadlines  
✓ Cancelled order does not contribute to remaining demand  
✓ Orders screen counts update correctly after changes  
✓ No race conditions or deadlocks during concurrent attempts
