# Faire Connector Quick Start

## 5-Minute Verification

If you just want to verify the implementation works without running all test cases:

### 1. Create Test Database (2 min)

```powershell
cd C:\Users\Bret\Documents\GitHub\penguinplank\.worktrees\faire-connector

# Drop and recreate test database
sqlcmd -S "(localdb)\MSSQLLocalDB" -Q "IF EXISTS (SELECT 1 FROM sys.databases WHERE name = 'PenguinPlank_FaireTest') BEGIN ALTER DATABASE PenguinPlank_FaireTest SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE PenguinPlank_FaireTest; END"

sqlcmd -S "(localdb)\MSSQLLocalDB" -Q "RESTORE DATABASE PenguinPlank_FaireTest FROM DISK='C:\Users\Bret\pp-backups\PenguinPlank_Dev-scratch-source.bak' WITH MOVE 'PenguinPlank_Dev' TO 'C:\Users\Bret\AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\MSSQLLocalDB\PenguinPlank_FaireTest.mdf', MOVE 'PenguinPlank_Dev_log' TO 'C:\Users\Bret\AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\MSSQLLocalDB\PenguinPlank_FaireTest_log.ldf', REPLACE"

# Apply migrations
$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=PenguinPlank_FaireTest;Trusted_Connection=True;MultipleActiveResultSets=true"
dotnet ef database update --project src\PenguinPlank.Infrastructure --startup-project src\PenguinPlank.Api
```

### 2. Verify Migration Applied (30 sec)

```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -d PenguinPlank_FaireTest -Q "SELECT TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = 'FaireOrderSyncStates'"
```

**Expected:** "FaireOrderSyncStates" appears

### 3. Check Build Status (1 min)

```powershell
dotnet build -c Debug -warnaserror
dotnet format --verify-no-changes
```

**Expected:** 0 errors, 0 warnings, format clean

### 4. Create Test Order (1 min)

```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -d PenguinPlank_FaireTest -Q "
DECLARE @OrderId UNIQUEIDENTIFIER = NEWID();
DECLARE @LineId UNIQUEIDENTIFIER = NEWID();
INSERT INTO FaireOrders (Id, Source, OrderNumber, OrderDate, ShipDate, RetailerName, RetailerNameSetManually, CreatedAtUtc, UpdatedAtUtc) VALUES (@OrderId, 0, 'TEST-001', '2026-12-16', '2026-12-25', 'Test Retailer', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
INSERT INTO FaireOrderLines (Id, FaireOrderId, Position, Sku, Description, Quantity, UnitPrice, CreatedAtUtc, UpdatedAtUtc) VALUES (@LineId, @OrderId, 1, 'TEST-SKU', 'Test Product', 5, 25.00, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
SELECT 'Test order created: TEST-001';"
```

### 5. Verify Open Orders Query (30 sec)

```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -d PenguinPlank_FaireTest -Q "
SELECT o.OrderNumber, o.RetailerName, o.ShipDate, SUM(l.Quantity) AS Units
FROM FaireOrders o
INNER JOIN FaireOrderLines l ON o.Id = l.FaireOrderId
WHERE o.ShippedAtUtc IS NULL
GROUP BY o.OrderNumber, o.RetailerName, o.ShipDate;"
```

**Expected:** TEST-001 appears with 5 units

---

## ✅ You're Done!

If all 5 steps succeed:
- ✅ Migration works
- ✅ Build passes
- ✅ Database schema correct
- ✅ Integration queries work

**Next:** See `TESTING_INSTRUCTIONS.md` for comprehensive verification, or proceed to open PR #74.

---

## Open PR #74

```powershell
git push origin feature/faire-connector

# Then on GitHub:
# - Open PR: feature/faire-connector → main
# - Title: "Faire automatic order synchronization"
# - Description: Include verification results (paste output from steps above)
# - Link to PR #73 as dependency
```

---

## Full Testing

For complete verification of all 3 test cases, see:
- **TESTING_INSTRUCTIONS.md** — Step-by-step detailed verification
- **VERIFICATION_PLAN.md** — Original verification plan with fixtures
- **IMPLEMENTATION_SUMMARY.md** — Complete implementation details
