# MANUAL BROWSER VERIFICATION STEPS FOR PR #81

**App URL**: http://localhost:5256  
**App Status**: RUNNING (PID 32456)  
**Database**: PenguinPlank_Dev with order 99001 seeded

---

## PRE-VERIFICATION DATABASE STATE (Confirmed)

**Existing Order**:
- Order ID: BC59A393-535A-4339-B2AC-26A0B7E4544D
- Order Number: 99001 (unprefixed - legacy format)
- Source: Willaphant (2)
- Retailer: Test Retailer 1
- Line: 3 units × PP-BOARD-01
- Variant ID: D9C65063-745C-4395-888C-D5EC202379BF

**Current Demand**: 8 units for PP-BOARD-01 (baseline 5 + seeded order 3)

---

## TEST 1: Legacy Order Deduplication (99001 → WP-99001)

### Browser Steps

1. **Navigate** to http://localhost:5256
2. **Sign in** as Owner
3. **Navigate** to Order Processing → Manual Paste (or wherever the manual paste UI is located)
4. **Open** test-99001-import.html from repository root
5. **Copy** entire contents:
\\\html
<!DOCTYPE html>
<html><body>
<table>
<tr><td>Order Number:</td><td>WP-99001</td></tr>
<tr><td>Order Date:</td><td>12/01/2026</td></tr>
<tr><td>Ship By:</td><td>12/15/2026</td></tr>
<tr><td>Retailer:</td><td>Test Retailer 1</td></tr>
</table>
<table class='order-items'>
<thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
<tbody>
<tr><td>PP-BOARD-01</td><td>Walnut Cutting Board</td><td>3</td><td>$45.00</td></tr>
</tbody>
</table>
</body></html>
\\\

6. **Paste** into the form
7. **Click Preview**
8. **Verify** PP-BOARD-01 is recognized (should auto-match, no "unmatched SKU" warning)
9. **Click Confirm Import**
10. **Record the message** you see (expected: deduplication message, NOT "new order created")

### Post-Import Verification Queries

After completing the browser steps above, run these SQL queries to verify deduplication worked:

\\\sql
-- Should return 1 (not 2)
SELECT COUNT(*) AS OrderCount FROM FaireOrders 
WHERE OrderNumber IN ('99001', 'WP-99001') AND Source = 2;

-- Should return original order: ID = BC59A393-..., OrderNumber = 99001
SELECT Id, OrderNumber, RetailerName, OrderDate, ShipDate 
FROM FaireOrders 
WHERE OrderNumber IN ('99001', 'WP-99001');

-- Should return 8 (unchanged from seed, NOT 11)
SELECT SUM(Quantity) AS TotalDemand FROM FaireOrderLines 
WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE ShippedAtUtc IS NULL) 
  AND VariantId = 'D9C65063-745C-4395-888C-D5EC202379BF';
\\\

### Expected Results ✅

- **Import message**: Indicates existing order found (deduplication)
- **Order count**: 1 (proves no duplicate created)
- **Order ID**: BC59A393-535A-4339-B2AC-26A0B7E4544D (unchanged)
- **Order Number**: 99001 (preserved original unprefixed format)
- **Demand**: 8 units (unchanged - proves lines weren't duplicated)

### Failure Indicators ❌

- Order count = 2 → Deduplication failed
- Demand = 11 → Lines were duplicated
- New Order ID → Original order wasn't found

---

## NEXT: Browser Tests 3-6 (Fake IMAP Workflows)

After Test 1 is verified, we'll proceed with:
- Test 3: Queue → Manual Paste → Replay (fixture-99003.html)
- Test 4: Confirm Import from queue (fixture-99004.html)
- Test 5: Discard workflow (fixture-99005.html)
- Test 6: Stale mailbox reference handling

**Note**: These require understanding how to trigger fake IMAP sync. The configuration shows:
- OrderSyncIntervalMinutes: 0 (auto-polling disabled)
- ImapServer: "fake-dev.example.com" (fake mode active)

We may need to find a manual "Sync Now" button or trigger sync through code/API.

---

## QUICK REFERENCE

**App**: http://localhost:5256 (PID 32456)  
**Test File**: test-99001-import.html  
**Expected**: Deduplication prevents duplicate order  
**Verify**: Run SQL queries after import to confirm counts

