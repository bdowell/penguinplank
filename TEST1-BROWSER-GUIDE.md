# PR #81 - BROWSER VERIFICATION GUIDE

**Last Updated**: 2026-12-18 06:32:02  
**App URL**: http://localhost:5256  
**Status**: Running (PID 32456)

---

## VERIFICATION TEST 1: Legacy Order Deduplication

### Purpose
Verify that importing order "WP-99001" via manual paste correctly finds and reuses the existing order "99001" (without WP- prefix) instead of creating a duplicate.

### Pre-Test Database State (CONFIRMED ✅)
\\\
Order ID:     BC59A393-535A-4339-B2AC-26A0B7E4544D
Order Number: 99001 (unprefixed - legacy format)
Source:       Willaphant (2)
Retailer:     Test Retailer 1
Line Item:    3 × PP-BOARD-01 (Walnut Cutting Board)
Variant ID:   D9C65063-745C-4395-888C-D5EC202379BF
Current Demand: 8 units (baseline 5 + test order 3)
\\\

---

## STEP-BY-STEP INSTRUCTIONS

### Step 1: Navigate to Order Processing
1. Open browser → http://localhost:5256
2. Sign in as Owner
3. Click **"Orders"** in navigation (or navigate directly to http://localhost:5256/orders)
4. Click **"Order Processing"** tab at the top of the page
5. You should see the Order Planning interface

### Step 2: Open Manual Paste Panel
1. Look for a button labeled **"Paste Willaphant Email"** (should be near the top of the Order Processing view)
2. Click it to expand the paste panel
3. You should see a textarea with placeholder text: "Paste the Willaphant order notification email here..."

### Step 3: Paste Test Fixture
1. Open the file **test-99001-import.html** in a text editor
2. Copy the ENTIRE contents (Ctrl+A, Ctrl+C)
3. Paste into the textarea in the browser
4. Click the **"Preview"** button (or similar - check for a button to parse/preview the email)

### Step 4: Verify SKU Matching
**Expected**: The preview should show:
- Order Number: WP-99001
- Order Date: 12/01/2026 (or Dec 1, 2026)
- Ship Date: 12/15/2026 (or Dec 15, 2026)
- 1 line item: PP-BOARD-01, Quantity 3
- **SKU should be matched** (green checkmark or "Matched" indicator)
- **NO "unmatched SKU" warning**

If PP-BOARD-01 shows as unmatched, something is wrong with the variant data. Proceed anyway but note this.

### Step 5: Confirm Import
1. Click the **"Confirm Import"** or **"Import"** button
2. **RECORD THE MESSAGE** that appears (critical for verification)

**Expected Message Types**:
- ✅ GOOD: "Order already exists" or "Duplicate order detected" or similar deduplication message
- ❌ BAD: "Order WP-99001 imported successfully" or "New order created" (indicates deduplication failed)

**WRITE DOWN EXACT MESSAGE HERE**: _________________________________

### Step 6: Run Verification Queries

After import, run these SQL commands to verify the results:

\\\sql
-- Query 1: Count orders (should return 1, not 2)
SELECT COUNT(*) AS OrderCount 
FROM FaireOrders 
WHERE OrderNumber IN ('99001', 'WP-99001') AND Source = 2;
-- Expected: 1

-- Query 2: Check order details (should show original order unchanged)
SELECT Id, OrderNumber, RetailerName, OrderDate, ShipDate 
FROM FaireOrders 
WHERE OrderNumber IN ('99001', 'WP-99001');
-- Expected: 
--   Id = BC59A393-535A-4339-B2AC-26A0B7E4544D
--   OrderNumber = 99001 (NOT WP-99001)
--   RetailerName = Test Retailer 1

-- Query 3: Check demand (should still be 8, not 11)
SELECT SUM(Quantity) AS TotalDemand 
FROM FaireOrderLines 
WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE ShippedAtUtc IS NULL) 
  AND VariantId = 'D9C65063-745C-4395-888C-D5EC202379BF';
-- Expected: 8 (unchanged from pre-test)
\\\

---

## VERIFICATION RESULTS

### Test 1 Results

**Import Message**: _____________________________________________________

**Query 1 Result (Order Count)**: ______

**Query 2 Result (Order ID)**: ____________________________________

**Query 2 Result (Order Number)**: __________

**Query 3 Result (Demand)**: ______

### Pass/Fail Criteria

✅ **PASS** if:
- Order Count = 1
- Order ID = BC59A393-535A-4339-B2AC-26A0B7E4544D (unchanged)
- Order Number = 99001 (original preserved)
- Demand = 8 (unchanged)
- Import message indicates deduplication

❌ **FAIL** if:
- Order Count = 2 (duplicate created)
- Order ID changed (new order created)
- Demand = 11 (lines duplicated)
- Import message says "new order"

### Result: ⬜ PASS / ⬜ FAIL

---

## TROUBLESHOOTING

**If app won't load**: Check that PID 32456 is still running:
\\\powershell
Get-Process -Id 32456 -ErrorAction SilentlyContinue
\\\

**If sign-in fails**: You may need to provide Owner credentials. If you don't have them, we'll need to create a test user or reset the password.

**If "Paste Willaphant Email" button is missing**: The feature may be under a different menu or require Owner role. Check the Orders page carefully.

**If SKU shows as unmatched**: This is a data issue, not a code issue. The deduplication test can still proceed - note it in the results.

---

## NEXT STEPS AFTER TEST 1

Once Test 1 is complete and verified, we'll proceed with:
- Test 2: Integration test for reverse direction (code-based, not browser)
- Test 3: Fake IMAP sync → manual paste → replay deduplication
- Tests 4-6: Queue workflows (Confirm, Discard, Stale mailbox)

