# Faire Connector Verification Plan

## Status: AWAITING PR #73 MERGE

The Faire connector implementation is paused until PR #73 (feature/shopify-auto-sync) merges into main.

**Workflow ID:** wf_8624136579aa2bfe  
**Current State:** Paused after setup step  
**Branch:** feature/faire-connector (based on origin/main 8672ef3)

## Post-Merge Actions

1. **Fetch and Rebase:**
   ```powershell
   cd C:\Users\Bret\Documents\GitHub\penguinplank\.worktrees\faire-connector
   git fetch origin
   git rebase origin/main
   ```

2. **Resume Workflow:**
   ```powershell
   # Via update_workflow tool with workflowId wf_8624136579aa2bfe, action update_status, status running
   ```

3. **Execute Verification Cases (described below)**

---

## Verification Case 1: Order Deduplication and Preservation

### Objective
Verify that importing a Faire packing slip and then syncing the same order via API twice produces:
- **One order** in unified Orders screen
- **One contribution** to remaining demand in Order Planning
- **Preserved** existing SKU mappings
- **Preserved** linked workshop batch (ShopifyOrderReference)

### Setup Fixtures

**Synthetic Packing Slip (PDF):**
- Order Number: `FAIRE-TEST-001`
- Order Date: 2026-12-10
- Ship Date: 2026-12-20
- Retailer: `Test Retailer LLC`
- Lines:
  - SKU: `BREAD-CH-01`, Description: "Bread Board - Cherry", Qty: 2, Unit Price: $45.00
  - SKU: `CUTT-WN-02`, Description: "Cutting Board - Walnut", Qty: 1, Unit Price: $65.00

**Manual Catalog Mapping (Pre-sync):**
- Line 1 (BREAD-CH-01) → Mapped to variant `{real-variant-id-1}` (Bread Board — Cherry, SKU: BREAD-CH-01)
- Line 2 (CUTT-WN-02) → Mapped to variant `{real-variant-id-2}` (Cutting Board — Walnut, SKU: CUTT-WN-02)
- Verify MapLineAsync sets VariantId

**Shopify Link (Pre-sync):**
- Faire order linked to Shopify order `#1042` via LinkShopifyOrderAsync
- ShopifyOrderReference = "#1042"

**Synthetic Faire API Response (GET /api/v2/orders):**
```json
{
  "orders": [
    {
      "token": "FAIRE-TEST-001",
      "created_at": "2026-12-10T08:00:00Z",
      "state": "OPEN",
      "shipment": {
        "ship_date": "2026-12-20"
      },
      "retailer": {
        "business_name": "Test Retailer LLC"
      },
      "items": [
        {
          "product_id": "faire-prod-123",
          "product_name": "Bread Board - Cherry",
          "sku": "BREAD-CH-01",
          "quantity": 2,
          "price_cents": 4500
        },
        {
          "product_id": "faire-prod-456",
          "product_name": "Cutting Board - Walnut",
          "sku": "CUTT-WN-02",
          "quantity": 1,
          "price_cents": 6500
        }
      ]
    }
  ],
  "page": 1,
  "limit": 50,
  "has_more": false
}
```

### Execution Steps

1. **Import Packing Slip:**
   ```csharp
   // POST /api/faire/orders (import PDF)
   var importResult = await ImportFaireOrder.ExecuteAsync(pdfBytes, replaceManualRetailerName: false, ...);
   var orderId = importResult.OrderId;
   ```

2. **Map Lines Manually:**
   ```csharp
   await catalog.MapLineAsync(line1Id, realVariantId1, eTag1, ct);
   await catalog.MapLineAsync(line2Id, realVariantId2, eTag2, ct);
   ```

3. **Link to Shopify Order:**
   ```csharp
   await catalog.LinkShopifyOrderAsync(orderId, "#1042", eTag, ct);
   ```

4. **Sync via API (First Time):**
   ```csharp
   // Inject fake HTTP handler returning synthetic Faire API response above
   await faireOrderSync.SyncAsync(ct);
   ```

5. **Sync via API (Second Time):**
   ```csharp
   await faireOrderSync.SyncAsync(ct);
   ```

### Expected Outcomes

**Database State (after both syncs):**
- **FaireOrders table:** 1 row with OrderNumber = `FAIRE-TEST-001`
- **FaireOrderLines table:** 2 rows (positions 1, 2)
- **VariantId:** Both lines retain mapped variant IDs (not null)
- **ShopifyOrderReference:** `#1042` (preserved)
- **RetailerName:** `Test Retailer LLC`
- **ShippedAtUtc:** null (state = OPEN)
- **Source:** `Faire` (or `FaireApi` if implementation distinguishes PDF vs API)

**Orders Screen (GET /api/orders or rendered OrdersPage.razor):**
- **Count:** 1 order visible
- **Order Number:** `FAIRE-TEST-001`
- **Recipient:** `Test Retailer LLC`
- **Ordered:** 2026-12-10
- **Ship by:** 2026-12-20
- **Items:** 3 (2 + 1)
- **Status:** Open
- **Products:** 2 matched (both SKUs match catalog)

**Order Planning (GET /api/faire/orders/deadlines or rendered OrderPlanningPage.razor):**
- **Open Orders:** 1 entry for FAIRE-TEST-001
- **Ship Date:** 2026-12-20
- **Ordered Units:** 3
- **Remaining Demand Calculation:**
  - Bread Board — Cherry: 2 units (if not yet allocated to production)
  - Cutting Board — Walnut: 1 unit (if not yet allocated)
- **Batch Link:** If Shopify order #1042 has linked batches, Faire order does not duplicate demand (verify via Workshop screen or planning API)

### Verification Queries

```sql
-- Verify single order
SELECT COUNT(*) FROM FaireOrders WHERE OrderNumber = 'FAIRE-TEST-001' AND Source = 'Faire';
-- Expected: 1

-- Verify mapped lines
SELECT Id, VariantId, Sku, Quantity FROM FaireOrderLines WHERE FaireOrderId = @orderId ORDER BY Position;
-- Expected: 2 rows, both VariantId not null

-- Verify Shopify link preserved
SELECT ShopifyOrderReference FROM FaireOrders WHERE OrderNumber = 'FAIRE-TEST-001';
-- Expected: '#1042'

-- Verify retailer name
SELECT RetailerName FROM FaireOrders WHERE OrderNumber = 'FAIRE-TEST-001';
-- Expected: 'Test Retailer LLC'
```

---

## Verification Case 2: Multi-Page Sync Failure and Recovery

### Objective
Verify that a sync failure after the first page succeeds:
- **Preserves** the last successful snapshot
- **Reports** the failure (error message, timestamp)
- **Does not duplicate** orders on clean retry

### Setup Fixtures

**Synthetic Faire API Responses:**

**First Request (page 1, succeeds):**
```json
{
  "orders": [
    {"token": "ORDER-001", "state": "OPEN", "items": [...], "retailer": {...}},
    {"token": "ORDER-002", "state": "OPEN", "items": [...], "retailer": {...}}
  ],
  "page": 1,
  "limit": 2,
  "has_more": true
}
```

**Second Request (page 2, fails):**
- HTTP 500 Internal Server Error or network timeout
- Or HTTP 429 Rate Limit Exceeded after retry exhaustion

**Third Request (clean retry, succeeds):**
```json
{
  "orders": [
    {"token": "ORDER-001", "state": "OPEN", "items": [...], "retailer": {...}},
    {"token": "ORDER-002", "state": "OPEN", "items": [...], "retailer": {...}},
    {"token": "ORDER-003", "state": "OPEN", "items": [...], "retailer": {...}}
  ],
  "page": 1,
  "limit": 50,
  "has_more": false
}
```

### Execution Steps

1. **Initial Sync (Partial Success):**
   ```csharp
   // Inject fake HTTP handler: page 1 succeeds (2 orders), page 2 throws HttpRequestException
   await faireOrderSync.SyncAsync(ct);
   // Expected: Sync fails mid-flight, logs error
   ```

2. **Verify Failure State:**
   ```csharp
   var syncState = await faireOrderSyncStateStore.GetCurrentAsync(ct);
   Assert.NotNull(syncState.LastErrorMessage);
   Assert.NotNull(syncState.LastErrorAtUtc);
   ```

3. **Verify Partial Data Preserved:**
   ```sql
   SELECT COUNT(*) FROM FaireOrders WHERE OrderNumber IN ('ORDER-001', 'ORDER-002');
   -- Expected: 2 (page 1 orders committed before page 2 failed)
   -- OR: 0 (if sync is transactional and rolls back on failure)
   ```
   - **Implementation Decision:** Document whether sync is transactional (all-or-nothing) or incremental (commit per page)

4. **Clean Retry:**
   ```csharp
   // Inject fake HTTP handler: single-page response with 3 orders
   await faireOrderSync.SyncAsync(ct);
   ```

5. **Verify No Duplicates:**
   ```sql
   SELECT OrderNumber, COUNT(*) FROM FaireOrders WHERE OrderNumber IN ('ORDER-001', 'ORDER-002', 'ORDER-003') GROUP BY OrderNumber;
   -- Expected: Each order appears once
   ```

### Expected Outcomes

**After Partial Failure:**
- **FaireOrderSyncState.LastErrorMessage:** "Failed to fetch page 2: Internal Server Error" (or similar)
- **FaireOrderSyncState.LastErrorAtUtc:** Set to failure timestamp
- **FaireOrderSyncState.LastSuccessfulSyncUtc:** Unchanged (last fully successful sync)
- **Orders in DB:** Either 0 (transactional rollback) or 2 (incremental commit of page 1)

**After Clean Retry:**
- **FaireOrderSyncState.LastSuccessfulSyncUtc:** Updated to retry timestamp
- **FaireOrderSyncState.LastErrorMessage:** Cleared (or preserved for history)
- **Orders in DB:** 3 unique orders (ORDER-001, ORDER-002, ORDER-003)
- **No Duplicates:** Each OrderNumber appears once in FaireOrders table

**Orders Screen:**
- Shows 3 Faire orders after successful retry
- Sync status indicator: "Last synced: 1 minute ago" (or similar)

---

## Verification Case 3: Concurrency Control and Planning Updates

### Objective
Verify that:
- **Manual refresh** and **scheduled sync** share the same concurrency guard (only one runs at a time)
- **Quantity changes**, **cancellation**, and **requested ship-date changes** from API are reflected in Order Planning

### Setup Fixtures

**Initial Faire Order (via first sync):**
```json
{
  "token": "ORDER-CONC-01",
  "state": "OPEN",
  "shipment": {"ship_date": "2026-12-25"},
  "items": [
    {"sku": "PROD-A", "quantity": 5, "product_name": "Product A"}
  ],
  "retailer": {"business_name": "Concurrent Test Retailer"}
}
```

**Updated Faire Order (via second sync):**
```json
{
  "token": "ORDER-CONC-01",
  "state": "OPEN",
  "shipment": {"ship_date": "2026-12-22"},
  "items": [
    {"sku": "PROD-A", "quantity": 3, "product_name": "Product A"}
  ],
  "retailer": {"business_name": "Concurrent Test Retailer"}
}
```

**Cancelled Order (via third sync):**
```json
{
  "token": "ORDER-CONC-01",
  "state": "CANCELLED",
  "shipment": {"ship_date": "2026-12-22"},
  "items": [
    {"sku": "PROD-A", "quantity": 3, "product_name": "Product A"}
  ],
  "retailer": {"business_name": "Concurrent Test Retailer"}
}
```

### Execution Steps

1. **Initial Sync:**
   ```csharp
   await faireOrderSync.SyncAsync(ct);
   // ORDER-CONC-01 created: Qty 5, Ship 2026-12-25, State OPEN
   ```

2. **Verify Initial Planning State:**
   ```csharp
   var deadlines = await faireOrderCatalog.ListOpenDeadlinesAsync(ct);
   var order = deadlines.Single(d => d.OrderNumber == "ORDER-CONC-01");
   Assert.Equal(2026-12-25, order.ShipDate);
   Assert.Equal(5, order.OrderedUnits);
   ```

3. **Trigger Overlapping Syncs:**
   ```csharp
   // Start manual refresh (via POST /api/faire/orders/refresh)
   var manualTask = faireOrderSync.RefreshAsync(ct);
   
   // Immediately trigger scheduled sync (simulate timer firing)
   var scheduledTask = faireOrderSync.SyncAsync(ct);
   
   await Task.WhenAll(manualTask, scheduledTask);
   ```

4. **Verify Concurrency Guard:**
   ```csharp
   // Check logs for "Sync already in progress, skipping" or similar message
   // OR: One task completes successfully, other returns early without error
   ```

5. **Second Sync (Quantity and Ship-Date Change):**
   ```csharp
   // Inject fake HTTP handler: quantity 5→3, ship_date 2026-12-25→2026-12-22
   await faireOrderSync.SyncAsync(ct);
   ```

6. **Verify Planning Updates:**
   ```csharp
   var deadlines = await faireOrderCatalog.ListOpenDeadlinesAsync(ct);
   var order = deadlines.Single(d => d.OrderNumber == "ORDER-CONC-01");
   Assert.Equal(2026-12-22, order.ShipDate);
   Assert.Equal(3, order.OrderedUnits);
   ```

7. **Third Sync (Cancellation):**
   ```csharp
   // Inject fake HTTP handler: state CANCELLED
   await faireOrderSync.SyncAsync(ct);
   ```

8. **Verify Cancelled Order Removed from Planning:**
   ```csharp
   var deadlines = await faireOrderCatalog.ListOpenDeadlinesAsync(ct);
   Assert.DoesNotContain(deadlines, d => d.OrderNumber == "ORDER-CONC-01");
   // Order no longer contributes to remaining demand
   ```

### Expected Outcomes

**Concurrency Control:**
- Only one sync executes at a time (verify via logs or timing)
- Second concurrent call either: waits for first to complete, or returns immediately with "already in progress" indication
- No race conditions: database state is consistent

**Quantity Change (5 → 3):**
- **FaireOrderLines.Quantity:** Updated to 3
- **Order Planning Remaining Demand:** Reduced by 2 units for PROD-A
- **Orders Screen Item Count:** Shows 3 items

**Ship-Date Change (2026-12-25 → 2026-12-22):**
- **FaireOrders.ShipDate:** Updated to 2026-12-22
- **Order Planning Ship-By:** Shows 2026-12-22
- **Orders Screen "Overdue" Filter:** Correctly includes/excludes based on new date

**Cancellation (OPEN → CANCELLED):**
- **FaireOrders.ShippedAtUtc:** Set (cancelled orders treated as closed) OR state column if added
- **Order Planning Open Orders:** ORDER-CONC-01 no longer appears
- **Orders Screen Open Count:** Decremented by 1
- **Remaining Demand:** No longer includes 3 units of PROD-A from this order

---

## Verification Case 4: Migration and CI Validation

### Objective
Verify the Faire sync state migration and model snapshot against the updated main branch (after PR #73 merges).

### Setup

**Expected Migration:**
- **Name:** `Add FaireOrderSyncState` or similar
- **Timestamp:** After AddShopifyOrderCustomerName (20261216144108) in PR #73
- **Up:**
  ```sql
  CREATE TABLE FaireOrderSyncStates (
    Id uniqueidentifier PRIMARY KEY,
    LastSuccessfulSyncUtc datetimeoffset NULL,
    LastAttemptUtc datetimeoffset NULL,
    LastErrorMessage nvarchar(max) NULL,
    LastErrorAtUtc datetimeoffset NULL,
    -- Version column for optimistic concurrency
  );
  ```
- **Down:**
  ```sql
  DROP TABLE FaireOrderSyncStates;
  ```

### Execution Steps

1. **Rebase onto Updated Main:**
   ```powershell
   cd C:\Users\Bret\Documents\GitHub\penguinplank\.worktrees\faire-connector
   git fetch origin
   git rebase origin/main
   ```

2. **Verify Migration Order:**
   ```powershell
   Get-ChildItem src\PenguinPlank.Infrastructure\Persistence\Migrations -Filter "*.cs" | 
     Where-Object { $_.Name -match '^\d{14}' } | 
     Sort-Object Name | 
     Select-Object -Last 5 Name
   ```
   - Expected: AddFaireOrderSyncState appears after AddShopifyOrderCustomerName (20261216144108)

3. **Verify Model Snapshot:**
   ```powershell
   Select-String -Path src\PenguinPlank.Infrastructure\Persistence\Migrations\PenguinPlankDbContextModelSnapshot.cs -Pattern "FaireOrderSyncState|CustomerName"
   ```
   - Expected: Contains both ShopifyOrders.CustomerName and FaireOrderSyncStates entity

4. **Build with Warnings as Errors:**
   ```powershell
   dotnet build -c Debug -warnaserror
   ```
   - Expected: Exit code 0

5. **Format Verification:**
   ```powershell
   dotnet format --verify-no-changes
   ```
   - Expected: Exit code 0

6. **Run Existing Tests:**
   ```powershell
   dotnet test --no-build
   ```
   - Expected: 6902+ tests pass (new Faire tests may add to count)

7. **Push and Open PR #74:**
   ```powershell
   git push origin feature/faire-connector
   # Open PR on GitHub: feature/faire-connector → main
   # Title: "Faire automatic order synchronization"
   # Description: Link to verification results, dependency on #73
   ```

8. **Monitor CI:**
   - Check GitHub Actions build status
   - Review any test failures or warnings
   - Verify browser tests (if applicable)

### Expected Outcomes

**Migration:**
- Clean, additive migration
- Timestamp after all PR #73 migrations
- No conflicts with main branch migrations

**Model Snapshot:**
- Contains FaireOrderSyncStates entity
- Contains ShopifyOrders.CustomerName (from PR #73)
- Contains MetaConnections (from AddSocialPublishing on main)
- Consistent with current DbContext

**Build:**
- No compiler warnings or errors
- Format check passes
- All existing tests pass

**CI:**
- Build succeeds on ubuntu-latest and windows-latest
- Unit tests pass
- Integration tests pass (if Faire tests added)
- Code coverage maintains or improves

**PR #74 Ready for Review:**
- Clear description with verification results
- Screenshots or logs from fixture verification
- Migration reviewed (not applied)
- Credential setup instructions included

---

## Synthetic Fixtures Storage

Fixtures will be stored in:
```
C:\Users\Bret\Documents\GitHub\penguinplank\.agents\tasks\faire-connector\fixtures\
├── faire-api-responses\
│   ├── order-single.json
│   ├── order-page1-success.json
│   ├── order-page2-fail.json
│   ├── order-updated-quantity.json
│   ├── order-cancelled.json
│   └── order-dedup-test.json
├── packing-slips\
│   └── faire-test-001.pdf (synthetic or mock)
└── expected-outcomes\
    ├── case1-deduplication.md
    ├── case2-failure-recovery.md
    ├── case3-concurrency-updates.md
    └── case4-migration-ci.md
```

## Verification Execution Timeline

**Current:** PR #73 under review, fixtures prepared, workflow paused  
**After PR #73 Merges:** Rebase, resume workflow, run verification cases  
**After Verification:** Open PR #74 with results

## Notes

- All verification uses local test infrastructure (in-memory or LocalDB)
- No live Faire API calls
- No production database migrations
- Fixtures can be executed independently or as a suite
- Verification results will be documented in PR #74 description
