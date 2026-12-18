# Willaphant Mailbox Pilot Testing Plan

**Date**: 2026-12-18  
**Purpose**: Verify live Willaphant IMAP integration before production rollout  
**Prerequisites**: PR #81 merged to main, AddWillaphantSync migration applied

---

## Pilot Configuration

### Test Environment Setup
- **Database**: Use existing PenguinPlank_Dev (or create dedicated test DB)
- **Mailbox**: Dedicated test folder in production Willaphant mailbox
- **Polling**: Disabled initially (OrderSyncIntervalMinutes: 0)
- **Credentials**: Store in test-specific configuration
- **Safety**: Read-only IMAP access, no message deletion

### Configuration Script
\\\powershell
# Run from repository root as Owner
.\deploy\config\Set-WillaphantMailbox.ps1 
    -Server "imap.willaphant.com" 
    -Port 993 
    -Username "orders@example.com" 
    -Folder "INBOX/Test" 
    -OrderSyncIntervalMinutes 0
\\\

**Note**: Use actual IMAP credentials. Script stores them securely in LocalAppData with ACL.

---

## Phase 1: Manual Sync with One Real Email

### Prerequisites
- [ ] Test folder exists in Willaphant mailbox
- [ ] One real Willaphant order notification in test folder
- [ ] No prior sync state in database
- [ ] Development app running

### Test Steps

#### 1.1 Pre-Sync State
\\\sql
-- Record baseline
SELECT COUNT(*) AS ExistingWillaphantOrders FROM FaireOrders WHERE Source = 2;

-- Check sync state (should be empty)
SELECT * FROM WillaphantMailboxState;
SELECT * FROM ProcessedWillaphantMessages;
\\\

#### 1.2 Manual Sync Execution
1. Navigate to http://localhost:5256/orders
2. Verify "Sync Willaphant Orders" button is visible
3. Click "Sync Now" button
4. Wait for sync to complete
5. **Record**: Sync status message displayed
6. **Record**: Number of orders processed

#### 1.3 Verify Order Import
\\\sql
-- Check new order
SELECT Id, OrderNumber, OrderDate, ShipDate, RetailerName, Source
FROM FaireOrders 
WHERE Source = 2 
ORDER BY CreatedAtUtc DESC;

-- Check line items
SELECT FOL.Position, FOL.Sku, FOL.Description, FOL.Quantity, 
       FOL.UnitPrice, PV.Name AS VariantName
FROM FaireOrderLines FOL
JOIN FaireOrders FO ON FOL.FaireOrderId = FO.Id
LEFT JOIN ProductVariants PV ON FOL.VariantId = PV.Id
WHERE FO.Source = 2
ORDER BY FO.CreatedAtUtc DESC, FOL.Position;
\\\

#### 1.4 Verify Sync State
\\\sql
-- Should have one message processed
SELECT * FROM ProcessedWillaphantMessages ORDER BY ProcessedAtUtc DESC;

-- Should have mailbox state recorded
SELECT FolderName, UidValidity, HighestModSeq, LastSyncUtc 
FROM WillaphantMailboxState;
\\\

#### 1.5 Record Results
- [ ] **Order Number**: _____________________
- [ ] **Order Date**: _____________________
- [ ] **Ship Date**: _____________________
- [ ] **Retailer**: _____________________
- [ ] **Line Count**: _____
- [ ] **SKU 1**: _____________ Qty: ____ Matched: [ ] Yes [ ] No
- [ ] **SKU 2**: _____________ Qty: ____ Matched: [ ] Yes [ ] No
- [ ] **SKU 3**: _____________ Qty: ____ Matched: [ ] Yes [ ] No
- [ ] **Planning Demand Before**: ____ units (record specific variant)
- [ ] **Planning Demand After**: ____ units (should increase by order qty)

---

## Phase 2: Deduplication Test (Sync Same Message Again)

### Purpose
Verify that syncing the same email twice does NOT create duplicate orders or double planning demand.

### Test Steps

#### 2.1 Record Pre-Duplicate State
\\\sql
-- Record order count and demand before second sync
SELECT COUNT(*) AS WillaphantOrderCount FROM FaireOrders WHERE Source = 2;

-- Record demand for specific variant from Phase 1
SELECT SUM(Quantity) AS TotalDemand 
FROM FaireOrderLines 
WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE ShippedAtUtc IS NULL)
  AND VariantId = 'VARIANT_ID_FROM_PHASE_1';
\\\

#### 2.2 Trigger Second Sync
1. Navigate to http://localhost:5256/orders
2. Click "Sync Now" button again
3. Wait for sync to complete
4. **Record**: Sync status message

#### 2.3 Verify No Duplication
\\\sql
-- Should still be same count (not +1)
SELECT COUNT(*) AS WillaphantOrderCount FROM FaireOrders WHERE Source = 2;

-- Check for specific order (should be only one)
SELECT COUNT(*) AS DuplicateCheck, OrderNumber 
FROM FaireOrders 
WHERE Source = 2 AND OrderNumber = 'ORDER_NUMBER_FROM_PHASE_1'
GROUP BY OrderNumber;

-- Demand should be UNCHANGED
SELECT SUM(Quantity) AS TotalDemand 
FROM FaireOrderLines 
WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE ShippedAtUtc IS NULL)
  AND VariantId = 'VARIANT_ID_FROM_PHASE_1';

-- Should still have one processed message (not duplicated)
SELECT COUNT(*) AS ProcessedMessageCount FROM ProcessedWillaphantMessages;
\\\

#### 2.4 Record Results
- [ ] **Order Count**: ____ (expected: same as Phase 1)
- [ ] **Duplicate Check**: ____ (expected: 1)
- [ ] **Planning Demand**: ____ (expected: unchanged from Phase 1)
- [ ] **Processed Messages**: ____ (expected: 1)
- [ ] **Sync Message**: _____________________

**Expected**: Deduplication prevents duplicate order. IMAP message UID tracking prevents reprocessing.

---

## Phase 3: Enable Scheduled Polling (One Cycle)

### Purpose
Verify automatic polling works correctly with real IMAP connection.

### Configuration Update
\\\powershell
# Enable polling (15-minute interval)
.\deploy\config\Set-WillaphantMailbox.ps1 
    -Server "imap.willaphant.com" 
    -Port 993 
    -Username "orders@example.com" 
    -Folder "INBOX/Test" 
    -OrderSyncIntervalMinutes 15
\\\

### Test Steps

#### 3.1 Restart API
\\\powershell
# Stop existing process
Get-Process | Where-Object { .ProcessName -eq 'PenguinPlank.Api' } | Stop-Process -Force

# Start with new configuration
cd src/PenguinPlank.Api
dotnet run --environment Development
\\\

#### 3.2 Monitor Startup
Check application logs for:
- [ ] "Willaphant order sync service starting"
- [ ] "IMAP credentials found"
- [ ] "Next sync scheduled" (should show time ~15 minutes from start)

#### 3.3 Wait for One Scheduled Sync
- Wait 15+ minutes for first scheduled sync
- Monitor Orders page for status update
- Check application logs for sync activity

#### 3.4 Verify Scheduled Sync
\\\sql
-- Check last sync time
SELECT LastSyncUtc FROM WillaphantMailboxState;

-- Should be recent (within last few minutes)
SELECT DATEDIFF(MINUTE, LastSyncUtc, GETUTCDATE()) AS MinutesSinceLastSync
FROM WillaphantMailboxState;
\\\

#### 3.5 Record Results
- [ ] **Polling Started**: [ ] Yes [ ] No
- [ ] **First Scheduled Sync Time**: _____________________
- [ ] **Sync Completed**: [ ] Yes [ ] No
- [ ] **New Orders Found**: ____ (expected: 0, since same message)
- [ ] **Application Logs**: Reviewed [ ] Yes [ ] No
- [ ] **Errors/Warnings**: _____________________

---

## Phase 4: Test Review Queue (Unmatched SKU)

### Setup
- Place a Willaphant email with an unmatched SKU in test folder
- Or manually edit a test email to have fake SKU

### Test Steps

#### 4.1 Trigger Sync
1. Navigate to http://localhost:5256/orders
2. Click "Sync Now"
3. **Record**: Sync status message

#### 4.2 Check Review Queue
1. Navigate to http://localhost:5256/willaphant-review
2. Verify unmatched order appears in queue
3. **Record**: Order number, unmatched SKU(s)

#### 4.3 Resolve and Import
1. For each unmatched line, select correct ProductVariant
2. Click "Confirm Import"
3. Verify order appears in All Orders
4. Verify review item removed from queue

#### 4.4 Record Results
- [ ] **Unmatched Order Number**: _____________________
- [ ] **Unmatched SKU**: _____________________
- [ ] **Resolved To**: _____________________
- [ ] **Import Successful**: [ ] Yes [ ] No
- [ ] **Review Item Removed**: [ ] Yes [ ] No
- [ ] **Order in All Orders**: [ ] Yes [ ] No

---

## Phase 5: Error Handling Tests

### 5.1 Unparseable Email
- Place invalid/corrupted email in test folder
- Sync and verify it goes to unparseable list
- Try "Retry" and confirm error handling

### 5.2 Stale Mailbox Reference
- Simulate mailbox reset (change UIDVALIDITY)
- Trigger sync
- Verify graceful degradation

### 5.3 Connection Failure
- Temporarily use invalid credentials
- Verify error message in UI
- Verify no crash/background service continues

---

## Pilot Results Summary Template

\\\markdown
# Willaphant Mailbox Pilot Results

**Date**: _____________________  
**Duration**: _____________________  
**Test Mailbox**: INBOX/Test  
**Database**: PenguinPlank_Dev

## Phase 1: Manual Sync ✅ / ❌
- Order imported: [ ] Success [ ] Failed
- Order number: _____________________
- Line items: ____ matched, ____ unmatched
- Planning demand: Updated correctly [ ] Yes [ ] No

## Phase 2: Deduplication ✅ / ❌
- Second sync prevented duplicate: [ ] Yes [ ] No
- Order count unchanged: [ ] Yes [ ] No
- Demand unchanged: [ ] Yes [ ] No

## Phase 3: Scheduled Polling ✅ / ❌
- Polling started: [ ] Yes [ ] No
- First scheduled sync: [ ] Success [ ] Failed
- Timing correct (~15 min): [ ] Yes [ ] No

## Phase 4: Review Queue ✅ / ❌
- Unmatched SKU detected: [ ] Yes [ ] No
- Manual resolution worked: [ ] Yes [ ] No
- Import after resolution: [ ] Yes [ ] No

## Phase 5: Error Handling ✅ / ❌
- Unparseable email handled: [ ] Yes [ ] No
- Stale mailbox handled: [ ] Yes [ ] No
- Connection failure graceful: [ ] Yes [ ] No

## Issues Found
1. _____________________
2. _____________________

## Recommendation
- [ ] Ready for production rollout
- [ ] Needs fixes before production
- [ ] Needs more testing

**Pilot Completed By**: _____________________  
**Sign-off Date**: _____________________
\\\

---

## Production Rollout (Post-Pilot)

### Prerequisites
- [ ] Pilot phases 1-3 completed successfully
- [ ] All issues resolved
- [ ] Sign-off from Owner

### Rollout Steps
1. Merge PR #81 to main (if not already merged)
2. Deploy to production server
3. Run AddWillaphantSync migration on production DB
4. Configure production mailbox credentials:
   \\\powershell
   .\deploy\config\Set-WillaphantMailbox.ps1 
       -Server "imap.willaphant.com" 
       -Port 993 
       -Username "orders@example.com" 
       -Folder "INBOX" 
       -OrderSyncIntervalMinutes 15
   \\\
5. Restart production API
6. Monitor first 24 hours for issues
7. Verify order imports against email notifications

### Production Monitoring
- Check Orders page daily for sync status
- Review application logs for IMAP errors
- Verify planning demand accuracy
- Monitor review queue for unmatched SKUs

---

## Rollback Plan

If pilot or production rollout encounters issues:

1. **Disable polling**:
   \\\powershell
   .\deploy\config\Set-WillaphantMailbox.ps1 
       -OrderSyncIntervalMinutes 0
   \\\

2. **Restart API** (stops background polling)

3. **Manual paste fallback**: Continue using Order Processing manual paste

4. **Review data**:
   \\\sql
   -- Identify any problematic imports
   SELECT * FROM FaireOrders WHERE Source = 2 ORDER BY CreatedAtUtc DESC;
   
   -- Remove if necessary (carefully!)
   DELETE FROM FaireOrderLines WHERE FaireOrderId = 'PROBLEM_ORDER_ID';
   DELETE FROM FaireOrders WHERE Id = 'PROBLEM_ORDER_ID';
   \\\

5. **Investigate logs** and fix issues before re-enabling

---

## Safety Notes

- Test folder isolation protects production orders
- Read-only IMAP prevents message deletion
- Polling disabled by default (must explicitly enable)
- Deduplication prevents double-import even with repeated sync
- Manual paste fallback always available
- Owner-only access to sync operations

---

**Next Step**: Configure test mailbox and begin Phase 1

