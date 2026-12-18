# PR #81 Manual Verification Results

**Tested SHA**: 3919392c53fefdc4e0476cd536c445a1504bde49
**Date**: 2026-12-18 05:36:09
**Verifier**: Automated verification setup + manual execution pending

## Test 1: Legacy Order Identity - Unprefixed to Prefixed

### Setup
\\\sql
-- Seed database with unprefixed order
DELETE FROM FaireOrderLines WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001'));
DELETE FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001');

INSERT INTO FaireOrders (Id, Source, OrderNumber, OrderDate, ShipDate, RetailerName, ShippedAtUtc, ShopifyOrderReference, RetailerNameSetManually, CreatedAtUtc, UpdatedAtUtc)
VALUES (NEWID(), 'Willaphant', '99001', '2026-12-01', '2026-12-15', 'Test Retailer 1', NULL, NULL, 0, GETUTCDATE(), GETUTCDATE());

-- Record the order ID
SELECT Id, OrderNumber FROM FaireOrders WHERE OrderNumber = '99001';
\\\

### Action
1. Create test email fixture with order number that parser extracts as "WP-99001"
2. Import through Order Processing manual paste OR sync
3. Parser will return OrderNumber = "WP-99001"
4. OrderImporter deduplication query checks both "WP-99001" and "99001"

### Expected Results
- ⬜ Import succeeds with \WasNewOrder = false\
- ⬜ Original order ID returned (same as seeded)
- ⬜ \SELECT COUNT(*) FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001')\ returns 1
- ⬜ \SELECT OrderNumber FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001')\ returns '99001' (preserved)
- ⬜ Order Planning demand unchanged

### Actual Results
- ⬜ **TO BE TESTED**

---

## Test 2: Prefixed Order Identity - Reverse Direction

### Setup
\\\sql
-- Seed database with prefixed order
DELETE FROM FaireOrderLines WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE OrderNumber IN ('99002', 'WP-99002'));
DELETE FROM FaireOrders WHERE OrderNumber IN ('99002', 'WP-99002');

INSERT INTO FaireOrders (Id, Source, OrderNumber, OrderDate, ShipDate, RetailerName, ShippedAtUtc, ShopifyOrderReference, RetailerNameSetManually, CreatedAtUtc, UpdatedAtUtc)
VALUES (NEWID(), 'Willaphant', 'WP-99002', '2026-12-01', '2026-12-15', 'Test Retailer 2', NULL, NULL, 0, GETUTCDATE(), GETUTCDATE());

-- Record the order ID
SELECT Id, OrderNumber FROM FaireOrders WHERE OrderNumber = 'WP-99002';
\\\

### Action
**Note**: Parser now always emits "WP-" prefix, so testing unprefixed import requires either:
- A) Temporarily modify parser for this test
- B) Create a unit test that directly calls OrderImporter with unprefixed number
- C) Use an old Milestone 1 email that the parser would extract without prefix

For verification purposes, we need to confirm the deduplication logic works both ways.

### Expected Results
- ⬜ Import succeeds with \WasNewOrder = false\
- ⬜ Original order ID returned
- ⬜ \SELECT COUNT(*) FROM FaireOrders WHERE OrderNumber IN ('99002', 'WP-99002')\ returns 1
- ⬜ \SELECT OrderNumber FROM FaireOrders WHERE OrderNumber IN ('99002', 'WP-99002')\ returns 'WP-99002' (preserved)
- ⬜ Order Planning demand unchanged

### Actual Results
- ⬜ **TO BE TESTED** (requires parser modification or unit test)

---

## Browser Verification - Fake IMAP

### Prerequisites
- Development app running on https://localhost:7290
- Fake IMAP configured
- Test fixtures prepared

### Test 3: Queue → Manual Paste → Replay Sync

#### Setup
Create test fixture: \ixture-99003.html\
\\\html
<!DOCTYPE html>
<html><body>
<table>
<tr><td>Order Number:</td><td>WP-99003</td></tr>
<tr><td>Order Date:</td><td>12/18/2026</td></tr>
<tr><td>Ship By:</td><td>12/25/2026</td></tr>
<tr><td>Retailer:</td><td>Browser Test Retailer</td></tr>
</table>
<table class='order-items'>
<thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
<tbody>
<tr><td>PP-TEST-NOMATCH</td><td>Unmatched Test Item</td><td>5</td><td>\.00</td></tr>
</tbody>
</table>
</body></html>
\\\

#### Actions & Verification

**Step 1: Record Baseline**
- ⬜ Navigate to Order Planning
- ⬜ Check demand for a known variant (record quantity)
- ⬜ Navigate to All Orders, count Willaphant orders

**Step 2: Sync with Unmatched SKU**
- ⬜ Place fixture-99003.html in fake IMAP inbox
- ⬜ Trigger sync (wait for 15-min cycle or manual button)
- ⬜ Expected: Order WP-99003 queued for review
- ⬜ Navigate to /willaphant-review
- ⬜ Verify: One review item with order WP-99003
- ⬜ Verify: Shows unmatched SKU 'PP-TEST-NOMATCH'

**Step 3: Manual Paste Resolution**
- ⬜ Navigate to Order Processing
- ⬜ Paste fixture-99003.html content
- ⬜ Click Preview
- ⬜ Resolve 'PP-TEST-NOMATCH' to actual variant (e.g., PP-BOARD-01)
- ⬜ Click Confirm Import
- ⬜ Expected: "Order WP-99003 imported successfully"

**Step 4: Verify After Manual Import**
- ⬜ Navigate to All Orders
- ⬜ Count Willaphant orders (should be +1 from baseline)
- ⬜ Verify: Order WP-99003 visible with correct retailer
- ⬜ Navigate to Order Planning
- ⬜ Verify: Demand for resolved variant increased by 5
- ⬜ **Record: Demand after manual import = ___**

**Step 5: Replay Sync**
- ⬜ Trigger sync again (fixture still in inbox)
- ⬜ Expected: Deduplication detects existing order
- ⬜ Navigate to /willaphant-review
- ⬜ Verify: Review item closed/removed
- ⬜ Navigate to All Orders
- ⬜ Verify: Still only ONE order WP-99003
- ⬜ Navigate to Order Planning
- ⬜ Verify: Demand unchanged from Step 4
- ⬜ **Record: Demand after replay = ___ (should equal Step 4)**

#### Results
- ⬜ **TO BE TESTED**

---

## Test 4: Confirm Import from Queue

### Setup
Create fixture: \ixture-99004.html\ (similar to above, different order number)

### Actions
- ⬜ Sync fixture-99004.html (unmatched SKU)
- ⬜ Navigate to /willaphant-review
- ⬜ For order WP-99004, resolve SKU in queue UI
- ⬜ Click "Confirm Import"
- ⬜ Verify: Order imported
- ⬜ Verify: Review item removed from queue
- ⬜ Verify: Order visible in All Orders
- ⬜ Verify: Demand updated correctly

### Results
- ⬜ **TO BE TESTED**

---

## Test 5: Discard from Queue

### Setup
Create fixture: \ixture-99005.html\

### Actions
- ⬜ Sync fixture-99005.html (unmatched SKU)
- ⬜ Navigate to /willaphant-review
- ⬜ For order WP-99005, click "Discard"
- ⬜ Verify: Review item removed
- ⬜ Verify: Order NOT in All Orders
- ⬜ Verify: Demand unchanged

### Results
- ⬜ **TO BE TESTED**

---

## Test 6: Retry with Stale Mailbox

### Setup
1. Create unparseable email reference in database
2. Reset mailbox UIDVALIDITY (simulates mailbox reset)

### Actions
- ⬜ Navigate to /willaphant-review (or unparseable list if available)
- ⬜ Click "Retry" on unparseable item
- ⬜ Expected: Error message about stale mailbox
- ⬜ Verify: Reference removed from database
- ⬜ Verify: User prompted to use manual paste fallback

### Results
- ⬜ **TO BE TESTED**

---

## Summary

### Database Tests
- Test 1 (99001 → WP-99001): ⬜ PENDING
- Test 2 (WP-99002 → 99002): ⬜ PENDING

### Browser Tests  
- Test 3 (Queue → Paste → Replay): ⬜ PENDING
- Test 4 (Confirm from Queue): ⬜ PENDING
- Test 5 (Discard): ⬜ PENDING
- Test 6 (Stale Mailbox): ⬜ PENDING

### Blockers
None identified in code review. All tests require manual execution with:
- Development database access
- Running development app
- Fake IMAP configuration
- Test fixtures

### Next Steps
1. Execute database tests (Test 1 & 2)
2. Set up fake IMAP with test fixtures
3. Execute browser tests (Test 3-6)
4. Record actual quantities and screenshots
5. Update this document with results
6. Update PR #81 description

---

**Note**: Tests are ready to execute. Manual verification required due to need for:
- Database write access
- Running application
- Browser interaction
- Quantity recording

