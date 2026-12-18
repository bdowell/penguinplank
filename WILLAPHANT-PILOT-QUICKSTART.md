# WILLAPHANT PILOT - QUICK START GUIDE

**Date**: 2026-12-18 06:39:47  
**Status**: Ready to begin  
**Prerequisites**: PR #81 ready for review, verification complete

---

## Quick Setup (5 minutes)

### 1. Configure Test Mailbox Credentials

\\\powershell
# From repository root
cd scripts
.\Set-WillaphantMailbox.ps1 
    -ImapServer "YOUR_IMAP_SERVER" 
    -Port 993 
    -Username "YOUR_EMAIL" 
    -Password "YOUR_PASSWORD" 
    -Folder "INBOX/Test"
\\\

**Note**: 
- Use dedicated test folder (e.g., "INBOX/Test" or "INBOX/Willaphant-Test")
- Polling is disabled by default (OrderSyncIntervalMinutes: 0 in appsettings.Development.json)
- Credentials stored in: `%LOCALAPPDATA%\PenguinPlank\willaphant-mailbox.json`

### 2. Ensure Test Email Exists
- Place ONE real Willaphant order notification in the test folder
- Verify it's a complete email with order number, dates, line items

### 3. Start Development App
\\\powershell
cd src/PenguinPlank.Api
dotnet run --environment Development
\\\

---

## Pilot Test Execution (30 minutes)

### TEST 1: Manual Sync - First Import ⏸️

**Pre-Test SQL**:
\\\sql
-- Record baseline
SELECT COUNT(*) AS ExistingOrders FROM FaireOrders WHERE Source = 2;
\\\

**Browser Steps**:
1. Navigate to http://localhost:5256/orders
2. Click "Sync Willaphant Orders" button
3. Wait for sync to complete
4. Navigate to All Orders tab
5. Find the new Willaphant order

**Record** (from All Orders):
- Order Number: _____________________
- Order Date: _____________________
- Ship Date: _____________________
- Retailer: _____________________
- Line Count: _____

**Post-Test SQL**:
\\\sql
-- Verify order imported
SELECT Id, OrderNumber, OrderDate, ShipDate, RetailerName 
FROM FaireOrders 
WHERE Source = 2 
ORDER BY CreatedAtUtc DESC;

-- Verify line items
SELECT Position, Sku, Description, Quantity, UnitPrice, VariantId
FROM FaireOrderLines 
WHERE FaireOrderId = (SELECT TOP 1 Id FROM FaireOrders WHERE Source = 2 ORDER BY CreatedAtUtc DESC)
ORDER BY Position;

-- Check for unmatched SKUs (VariantId IS NULL)
SELECT Sku, Description FROM FaireOrderLines 
WHERE FaireOrderId = (SELECT TOP 1 Id FROM FaireOrders WHERE Source = 2 ORDER BY CreatedAtUtc DESC)
  AND VariantId IS NULL;
\\\

**Result**: ⬜ PASS / ⬜ FAIL  
**Notes**: _____________________

---

### TEST 2: Deduplication - Second Sync ⏸️

**Pre-Test SQL**:
\\\sql
-- Record before second sync
SELECT COUNT(*) AS OrderCount FROM FaireOrders WHERE Source = 2;
SELECT OrderNumber FROM FaireOrders WHERE Source = 2;
\\\

**Browser Steps**:
1. Navigate to http://localhost:5256/orders
2. Click "Sync Willaphant Orders" again
3. Observe sync status message

**Post-Test SQL**:
\\\sql
-- Should be same count (not +1)
SELECT COUNT(*) AS OrderCount FROM FaireOrders WHERE Source = 2;

-- Verify no duplicate for specific order number
SELECT COUNT(*) AS DuplicateCheck, OrderNumber 
FROM FaireOrders 
WHERE Source = 2 
GROUP BY OrderNumber;
\\\

**Expected**:
- Order count unchanged
- Status message: "No new messages" or "0 orders processed"
- No duplicate orders

**Result**: ⬜ PASS / ⬜ FAIL  
**Notes**: _____________________

---

### TEST 3: Planning Demand Verification ⏸️

**Purpose**: Confirm imported order increases planning demand, and second sync doesn't double it

**Pick one variant from the imported order**:
- Variant SKU: _____________________
- Variant ID (from SQL): _____________________
- Quantity in order: _____

**SQL Check**:
\\\sql
-- Check demand for specific variant
SELECT SUM(Quantity) AS TotalDemand 
FROM FaireOrderLines 
WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE ShippedAtUtc IS NULL)
  AND VariantId = 'PASTE_VARIANT_ID_HERE';
\\\

**Expected**:
- Demand includes quantity from imported order
- Demand unchanged after second sync (Test 2)

**Demand After Test 1**: _____ units  
**Demand After Test 2**: _____ units (should be same)

**Result**: ⬜ PASS / ⬜ FAIL

---

### TEST 4: Enable Polling - One Scheduled Run (Optional) ⏸️

**Configuration Change**:
Edit `src/PenguinPlank.Api/appsettings.Development.json`:
\\\json
"Willaphant": {
  ...
  "OrderSyncIntervalMinutes": 15,  // Change from 0 to 15
  ...
}
\\\

**Steps**:
1. Stop the development app (Ctrl+C)
2. Update appsettings.Development.json
3. Restart: `dotnet run --environment Development`
4. Watch application startup logs for:
   - "Willaphant order sync service starting"
   - "Next sync scheduled" message
5. Wait 15+ minutes for first scheduled sync
6. Check Orders page for updated sync status

**Post-Sync SQL**:
\\\sql
SELECT LastSyncUtc FROM WillaphantMailboxState;
SELECT DATEDIFF(MINUTE, LastSyncUtc, GETUTCDATE()) AS MinutesSinceLastSync
FROM WillaphantMailboxState;
\\\

**Expected**:
- Polling starts at application startup
- First sync occurs ~15 minutes after start
- LastSyncUtc is recent

**Result**: ⬜ PASS / ⬜ FAIL  
**Notes**: _____________________

---

## Pilot Results Summary

### Environment
- **Database**: PenguinPlank_Dev
- **Test Folder**: _____________________
- **Test Email Order #**: _____________________
- **Pilot Date**: 2026-12-18

### Test Results
| Test | Status | Notes |
|------|--------|-------|
| Manual Sync (First) | ⬜ PASS / ⬜ FAIL | |
| Deduplication (Second) | ⬜ PASS / ⬜ FAIL | |
| Planning Demand | ⬜ PASS / ⬜ FAIL | |
| Scheduled Polling | ⬜ PASS / ⬜ FAIL | |

### Issues Found
1. _____________________
2. _____________________
3. _____________________

### Recommendation
- ⬜ **Ready for production** - All tests passed, no issues
- ⬜ **Needs fixes** - Issues found, requires code changes
- ⬜ **Needs more testing** - Unclear results, need additional verification

---

## Production Rollout Checklist (After Pilot)

- [ ] Pilot tests completed successfully
- [ ] All issues resolved
- [ ] PR #81 merged to main
- [ ] Deploy to production server
- [ ] Run AddWillaphantSync migration on production DB
- [ ] Configure production mailbox (use actual INBOX folder, not Test)
- [ ] Set OrderSyncIntervalMinutes to 15 in production appsettings
- [ ] Restart production API
- [ ] Monitor first 24 hours
- [ ] Verify orders match email notifications

---

## Rollback Procedure

If issues occur during pilot or production:

1. **Disable polling**: Set OrderSyncIntervalMinutes to 0
2. **Restart API**: Stops background polling
3. **Use manual paste**: Order Processing fallback always available
4. **Investigate logs**: Check application logs for errors
5. **Review data**: Verify imported orders are correct

---

## Safety Notes ✅
- ✅ Test folder isolation protects production emails
- ✅ Read-only IMAP (no message deletion)
- ✅ Polling disabled by default
- ✅ Deduplication prevents double-import
- ✅ Manual paste fallback always available
- ✅ Owner-only access

---

**NEXT STEP**: Configure test mailbox credentials and start Test 1

