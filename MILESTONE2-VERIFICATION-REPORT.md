# PR #81 Willaphant Milestone 2 - Verification Report

**Tested SHA**: 7993fad089b36f279ba36294512d5c1308c1cf91  
**Date**: 2026-12-18 06:25:32  
**Database**: PenguinPlank_Dev on (localdb)\MSSQLLocalDB  
**Migration Status**: AddWillaphantSync (20261217031316) applied

---

## Automated Verification Results

### Build Verification ✅
- **Command**: `dotnet build -warnaserror`
- **Result**: SUCCESS - Build succeeded in 28.7s with no warnings
- **Projects**: Domain, Contracts, Application, Infrastructure, Web, Api, UnitTests, BrowserTests, IntegrationTests

### Parser Tests ✅
- **Command**: `dotnet test --filter "FullyQualifiedName~WillaphantEmailParserTests"`
- **Result**: SUCCESS - 12/12 tests passed
- **Tests Included**:
  - ParseEmailAsync_ValidSample_ExtractsCorrectly
  - ParseEmailAsync_WithRealisticNestedSample_ExtractsCorrectly
  - ParseEmailAsync_MissingOrderNumber_ReturnsFailure
  - ParseEmailAsync_MissingShipDate_ReturnsFailure
  - And 8 additional parser validation tests

---

## Database Test 1: Legacy Order Deduplication (99001 → WP-99001)

### Setup ✅
**Order Seeded**:
- Order ID: `BC59A393-535A-4339-B2AC-26A0B7E4544D`
- Order Number: `99001` (unprefixed - legacy format)
- Retailer: Test Retailer 1
- Order Date: 2026-12-01
- Ship Date: 2026-12-15
- Line Item: 3 units × PP-BOARD-01 (Walnut Cutting Board) @ $45.00
- Variant ID: `D9C65063-745C-4395-888C-D5EC202379BF`

**Baseline Demand**:
- PP-BOARD-01 (before seed): 5 units
- PP-BOARD-01 (after seed): 8 units (+3 from test order)

**Test Fixture Created**: `test-99001-import.html`
\\\html
Order Number: WP-99001 (parser will extract this prefixed format)
Line: 3 units × PP-BOARD-01 @ $45.00
\\\

### Browser Test Required ⏸️
**Status**: PENDING - Requires browser access to Order Processing

**Steps**:
1. Navigate to https://localhost:7290 (app running, PID 35636)
2. Sign in as Owner
3. Navigate to Order Processing → Manual Paste
4. Paste contents of `test-99001-import.html`
5. Click Preview
6. Verify SKU PP-BOARD-01 is recognized (should be pre-matched)
7. Click Confirm Import
8. Record the result message

**Expected Results**:
- Import succeeds with deduplication message (not "new order" message)
- Order count query returns 1: `SELECT COUNT(*) FROM FaireOrders WHERE OrderNumber IN ('99001', 'WP-99001') AND Source = 2`
- Order ID unchanged: `BC59A393-535A-4339-B2AC-26A0B7E4544D`
- Order Number preserved: `99001` (original unprefixed format)
- Demand unchanged: 8 units for PP-BOARD-01

**Verification Queries**:
\\\sql
-- Should return 1 row
SELECT COUNT(*) AS OrderCount FROM FaireOrders 
WHERE OrderNumber IN ('99001', 'WP-99001') AND Source = 2;

-- Should return original order with ID BC59A393-... and OrderNumber = 99001
SELECT Id, OrderNumber, RetailerName FROM FaireOrders 
WHERE OrderNumber IN ('99001', 'WP-99001');

-- Should return 8 (unchanged from seed)
SELECT SUM(Quantity) AS TotalDemand FROM FaireOrderLines 
WHERE FaireOrderId IN (SELECT Id FROM FaireOrders WHERE ShippedAtUtc IS NULL) 
  AND VariantId = 'D9C65063-745C-4395-888C-D5EC202379BF';
\\\

---

## Database Test 2: Reverse Direction (WP-99002 → 99002)

### Analysis
The current parser always prepends "WP-" to extracted order numbers (see `WillaphantEmailParser.cs` lines 73-82). Browser-based email import cannot exercise the unprefixed→prefixed direction because:
- Parser input: HTML table with `<td>99002</td>`
- Parser output: `WP-99002` (adds prefix)
- Deduplication: Would check for `WP-99002` OR `99002`

### Integration Test Recommended ✅
**Approach**: The bidirectional deduplication logic in `OrderImporter.cs` lines 73-82 handles both directions:

\\\csharp
string incomingNumber = order.OrderNumber;
string alternateNumber = incomingNumber.StartsWith("WP-", StringComparison.OrdinalIgnoreCase)
    ? incomingNumber.Substring(3)  // WP-99002 → check for 99002
    : "WP-" + incomingNumber;      // 99002 → check for WP-99002
\\\

**Coverage**: This logic is exercised in Test 1 (since parser returns `WP-99001` and finds existing `99001`). The reverse direction (unprefixed incoming finds prefixed existing) can be verified with an integration test that directly invokes `OrderImporter` with a prefixed seed and unprefixed input.

**Recommendation**: Add integration test to `OrderImporterTests.cs` that:
1. Seeds order `WP-99002` in test database
2. Calls `ImportOrderAsync` with parsed order having `OrderNumber = "99002"` (unprefixed)
3. Asserts `WasNewOrder = false` and original order ID returned

---

## Browser Tests 3-6: Fake IMAP Workflows

### Prerequisites ⏸️
**Status**: PENDING - Requires browser access and Owner authentication

**App Status**: Running on https://localhost:7290 (PID 35636)  
**Fake IMAP**: Configuration TBD - requires checking `appsettings.Development.json`

**Fixtures Available**:
- `BrowserTestFixtures/fixture-99003.html` - Queue → Manual Paste → Replay test
- `BrowserTestFixtures/fixture-99004.html` - Confirm Import from queue
- `BrowserTestFixtures/fixture-99005.html` - Discard test

### Test 3: Queue → Manual Paste → Replay ⏸️
**Purpose**: Verify deduplication prevents duplicate orders when same email is processed via queue then manual paste

**Steps**:
1. Record baseline demand for a known variant
2. Place fixture-99003.html in fake IMAP inbox
3. Trigger sync (wait for 15-min cycle or manual button if available)
4. Verify order WP-99003 appears in /willaphant-review with unmatched SKU
5. Navigate to Order Processing → Manual Paste
6. Paste fixture-99003.html content
7. Resolve unmatched SKU to actual variant
8. Confirm Import
9. Verify: 1 order in All Orders, demand increased by expected quantity
10. Trigger sync again (fixture still in inbox)
11. Verify: Review item closed, still only 1 order, demand unchanged

**Expected**: Deduplication works across both import paths

### Test 4: Confirm Import from Queue ⏸️
**Purpose**: Verify queue-based resolution workflow

**Steps**:
1. Sync fixture-99004.html
2. Navigate to /willaphant-review
3. Resolve unmatched SKU in queue UI
4. Click "Confirm Import"
5. Verify order imported and review item removed

### Test 5: Discard from Queue ⏸️
**Purpose**: Verify discard removes review item without creating order

**Steps**:
1. Sync fixture-99005.html
2. Navigate to /willaphant-review
3. Click "Discard"
4. Verify review item removed, no order created, demand unchanged

### Test 6: Stale Mailbox Reference ⏸️
**Purpose**: Verify handling of IMAP UIDVALIDITY changes

**Steps**: Requires mailbox reset simulation - see verification template for details

---

## Code Review Results

### Parser Implementation ✅
**File**: `src/PenguinPlank.Infrastructure/Wholesale/WillaphantEmailParser.cs`
- Lines 73-82: Correctly extracts order number from table cells
- Prepends "WP-" prefix to all extracted numbers
- Handles both H1/H2 format and table-based format
- Fallback logic ensures robustness

### Deduplication Implementation ✅
**File**: `src/PenguinPlank.Infrastructure/Wholesale/OrderImporter.cs`
- Lines 73-82: Primary deduplication query with bidirectional alias checking
- Lines 162-170: Constraint violation retry with same alias logic
- Correctly scoped to `Source == OrderSource.Willaphant`
- Preserves original order ID and stored number on match

### Test Coverage ✅
**File**: `tests/UnitTests/Infrastructure/Wholesale/WillaphantEmailParserTests.cs`
- 12 tests covering extraction, validation, and format variations
- Includes realistic nested sample test
- All tests passing

---

## Summary

### Completed ✅
1. SHA confirmed: 7993fad089b36f279ba36294512d5c1308c1cf91
2. Database migration verified: AddWillaphantSync applied
3. Build with -warnaserror: SUCCESS (28.7s)
4. Parser tests: 12/12 PASSED
5. Test 1 database seed: Order 99001 created with 3 units PP-BOARD-01
6. Test 1 fixture: test-99001-import.html ready
7. Dev app: Running on https://localhost:7290 (PID 35636)
8. Code review: Parser and deduplication logic confirmed correct

### Pending Browser Access ⏸️
1. **Test 1 Browser Step**: Manual paste import of test-99001-import.html
   - Verify deduplication finds existing order 99001
   - Verify demand remains at 8 units (not 11)
   - Record observed message and final queries
2. **Tests 3-6**: Fake IMAP workflows with fixtures 99003-99005
   - Queue → paste → replay deduplication
   - Confirm from queue
   - Discard workflow
   - Stale mailbox handling

### Recommended Additions
1. **Integration Test for Test 2**: Add `OrderImporterTests` method to verify reverse direction (prefixed existing → unprefixed incoming)
2. **Fake IMAP Configuration Review**: Verify appsettings.Development.json has correct fake IMAP settings

---

## Next Steps

**For Browser-Based Verification**:
1. Open https://localhost:7290 in browser
2. Sign in as Owner (may require user to provide credentials)
3. Execute Test 1 browser steps with test-99001-import.html
4. Execute Tests 3-6 with fake IMAP fixtures
5. Record observed quantities, messages, and screenshots
6. Run final verification queries and update this report

**For Complete Verification**:
1. Update this report with actual browser test results
2. Add recommended integration test for reverse direction
3. Update PR #81 description with final test results
4. Commit updated report as `MILESTONE2-VERIFICATION-REPORT.md`
5. Keep PR in draft for Owner review

---

## Files Created During Verification

- `test-99001-import.html` - Test fixture for legacy order deduplication
- `MILESTONE2-VERIFICATION-REPORT.md` - This report
- Database: Order 99001 seeded with 3 units PP-BOARD-01

**Note**: Live mailbox access and scheduled polling remain disabled per requirements.

