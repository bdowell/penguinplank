# Case 1: Order Deduplication and Preservation

## Scenario
1. Import Faire packing slip for order FAIRE-TEST-001
2. Map SKUs manually to catalog variants
3. Link to Shopify order #1042
4. Sync same order via Faire API (first time)
5. Sync same order via Faire API (second time)

## Expected Database State

### FaireOrders Table
```sql
SELECT 
    OrderNumber, 
    RetailerName, 
    OrderDate, 
    ShipDate, 
    ShopifyOrderReference, 
    ShippedAtUtc, 
    Source
FROM FaireOrders 
WHERE OrderNumber = 'FAIRE-TEST-001';
```

**Expected Result (1 row):**
| OrderNumber | RetailerName | OrderDate | ShipDate | ShopifyOrderReference | ShippedAtUtc | Source |
|-------------|--------------|-----------|----------|-----------------------|--------------|--------|
| FAIRE-TEST-001 | Test Retailer LLC | 2026-12-10 | 2026-12-20 | #1042 | NULL | Faire |

**Key Assertions:**
- ✓ Exactly 1 row (no duplicates from multiple syncs)
- ✓ RetailerName preserved from packing slip import
- ✓ ShopifyOrderReference preserved (#1042 not overwritten)
- ✓ ShippedAtUtc is NULL (order state is OPEN)

### FaireOrderLines Table
```sql
SELECT 
    Position, 
    Sku, 
    Description, 
    Quantity, 
    VariantId, 
    MatchVerifiedAtUtc
FROM FaireOrderLines 
WHERE FaireOrderId = @orderId 
ORDER BY Position;
```

**Expected Result (2 rows):**
| Position | Sku | Description | Quantity | VariantId | MatchVerifiedAtUtc |
|----------|-----|-------------|----------|-----------|-------------------|
| 1 | BREAD-CH-01 | Bread Board - Cherry | 2 | {guid-variant-1} | NULL |
| 2 | CUTT-WN-02 | Cutting Board - Walnut | 1 | {guid-variant-2} | NULL |

**Key Assertions:**
- ✓ Exactly 2 rows (line count unchanged)
- ✓ VariantId not NULL for both lines (manual mappings preserved)
- ✓ Quantities unchanged (2 and 1)
- ✓ MatchVerifiedAtUtc NULL (not verified, but mapping preserved)

## Expected Orders Screen State

### GET /api/orders or rendered OrdersPage.razor

**Expected:**
- **Total open orders:** Includes 1 order for FAIRE-TEST-001
- **Order visible in list:** Yes
- **Order details:**
  - Marketplace: Faire
  - Order: FAIRE-TEST-001 (with link to Faire if supported)
  - Recipient: Test Retailer LLC
  - Ordered: 2026-12-10 (formatted per locale)
  - Ship by: 2026-12-20
  - Items: 3 (2 + 1)
  - Status: Open
  - Products: All matched (green badge)

## Expected Order Planning State

### GET /api/faire/orders/deadlines or rendered OrderPlanningPage.razor

**Expected:**
- **Open orders list:** Includes 1 entry for FAIRE-TEST-001
- **Deadline:**
  - Channel: Faire
  - Order Number: FAIRE-TEST-001
  - Retailer: Test Retailer LLC
  - Ship Date: 2026-12-20
  - Ordered Units: 3

### Remaining Demand Calculation

**If no production batches allocated yet:**
```sql
SELECT 
    pv.Sku,
    pv.Label AS VariantLabel,
    SUM(fol.Quantity) AS FaireDemand
FROM FaireOrderLines fol
INNER JOIN FaireOrders fo ON fol.FaireOrderId = fo.Id
INNER JOIN ProductVariants pv ON fol.VariantId = pv.Id
WHERE fo.ShippedAtUtc IS NULL
  AND fo.OrderNumber = 'FAIRE-TEST-001'
GROUP BY pv.Sku, pv.Label;
```

**Expected Result:**
| Sku | VariantLabel | FaireDemand |
|-----|--------------|-------------|
| BREAD-CH-01 | Bread Board — Cherry | 2 |
| CUTT-WN-02 | Cutting Board — Walnut | 1 |

**If Shopify order #1042 already has linked batches:**
- Verify that Faire order FAIRE-TEST-001 does NOT duplicate demand
- Expected: Shopify link indicates shared demand, only counted once in remaining demand totals
- Implementation decision: Document whether linked orders merge demand or track separately

## Verification SQL Queries

### 1. Single Order Check
```sql
SELECT COUNT(*) AS OrderCount
FROM FaireOrders
WHERE OrderNumber = 'FAIRE-TEST-001' AND Source = 'Faire';
-- Expected: 1
```

### 2. Mapped Lines Check
```sql
SELECT 
    COUNT(*) AS MappedLineCount
FROM FaireOrderLines fol
INNER JOIN FaireOrders fo ON fol.FaireOrderId = fo.Id
WHERE fo.OrderNumber = 'FAIRE-TEST-001'
  AND fol.VariantId IS NOT NULL;
-- Expected: 2 (both lines mapped)
```

### 3. Shopify Link Check
```sql
SELECT ShopifyOrderReference
FROM FaireOrders
WHERE OrderNumber = 'FAIRE-TEST-001';
-- Expected: '#1042'
```

### 4. Retailer Name Check
```sql
SELECT RetailerName, RetailerNameSetManually
FROM FaireOrders
WHERE OrderNumber = 'FAIRE-TEST-001';
-- Expected: 'Test Retailer LLC', FALSE (or TRUE if set manually during import)
```

### 5. No Duplicate Orders Check
```sql
SELECT OrderNumber, COUNT(*) AS DuplicateCount
FROM FaireOrders
WHERE OrderNumber = 'FAIRE-TEST-001'
GROUP BY OrderNumber
HAVING COUNT(*) > 1;
-- Expected: 0 rows (no duplicates)
```

## Test Implementation Notes

1. **Packing Slip Import:** Use existing `IFaireOrderCatalog.ImportAsync()` with synthetic PDF bytes or mock PDF parser
2. **Manual Mapping:** Use `IFaireOrderCatalog.MapLineAsync()` to set VariantId for both lines
3. **Shopify Link:** Use `IFaireOrderCatalog.LinkShopifyOrderAsync()` to set ShopifyOrderReference
4. **API Sync:** Inject fake HTTP handler returning `order-dedup-test.json` fixture
5. **Idempotency:** Call sync twice with same fixture, verify no duplication

## Success Criteria

✓ No duplicate orders after multiple syncs  
✓ Manual SKU mappings preserved (VariantId not null, unchanged)  
✓ Shopify order link preserved (ShopifyOrderReference not overwritten)  
✓ Retailer name preserved from initial import  
✓ One order visible on Orders screen  
✓ One demand contribution in Order Planning  
✓ Linked Shopify batches (if any) not duplicated in remaining demand
