# AddFaireSyncState Migration Correction

## Issue Found

The manually-created AddFaireSyncState migration (20261216150000) was missing columns and had incorrect schema:

### What Was Out of Sync

**Missing Columns:**
1. `CreatedAtUtc datetimeoffset NOT NULL` — Inherited from Entity base class
2. `UpdatedAtUtc datetimeoffset NOT NULL` — Inherited from Entity base class

**Incorrect Configuration:**
3. `LastErrorMessage nvarchar(max)` — Should be `nvarchar(2000)` per FaireOrderSyncStateConfiguration

### Root Cause

FaireOrderSyncState inherits from `Entity` base class:
```csharp
public sealed class FaireOrderSyncState : Entity
```

The `Entity` base class provides:
- `Id` (Guid)
- `CreatedAtUtc` (DateTimeOffset)
- `UpdatedAtUtc` (DateTimeOffset)

The manual migration only included domain-specific properties and missed the inherited Entity audit columns.

---

## Schema Changes Applied

### AddFaireSyncState Migration (Corrected)

**Table:** FaireOrderSyncStates

**Columns:**
| Column | Type | Nullable | Notes |
|--------|------|----------|-------|
| Id | uniqueidentifier | NO | Primary key |
| LastSuccessfulSyncUtc | datetimeoffset | YES | Faire-specific: last complete sync |
| LastAttemptUtc | datetimeoffset | YES | Faire-specific: last attempt |
| LastErrorMessage | nvarchar(2000) | YES | **CORRECTED:** Was nvarchar(max), now has 2000 char limit |
| LastErrorAtUtc | datetimeoffset | YES | Faire-specific: last error timestamp |
| **CreatedAtUtc** | datetimeoffset | NO | **ADDED:** Inherited from Entity |
| **UpdatedAtUtc** | datetimeoffset | NO | **ADDED:** Inherited from Entity |

**Primary Key:** PK_FaireOrderSyncStates (Id)

---

## Diagnostic Process

### Step 1: Detected Pending Model Changes

```powershell
dotnet ef migrations has-pending-model-changes --project src\PenguinPlank.Infrastructure --startup-project src\PenguinPlank.Infrastructure
# Output: Changes have been made to the model since the last migration.
```

### Step 2: Scaffolded Diagnostic Migration

```powershell
dotnet ef migrations add DiagnosticMigration
```

**DiagnosticMigration.Up() operations revealed:**
```csharp
// ALTER COLUMN to change LastErrorMessage max length
migrationBuilder.AlterColumn<string>(
    name: "LastErrorMessage",
    table: "FaireOrderSyncStates",
    type: "nvarchar(2000)",
    maxLength: 2000,
    nullable: true,
    oldClrType: typeof(string),
    oldType: "nvarchar(max)",
    oldNullable: true);

// ADD COLUMN CreatedAtUtc
migrationBuilder.AddColumn<DateTimeOffset>(
    name: "CreatedAtUtc",
    table: "FaireOrderSyncStates",
    type: "datetimeoffset",
    nullable: false,
    defaultValue: new DateTimeOffset(...));

// ADD COLUMN UpdatedAtUtc
migrationBuilder.AddColumn<DateTimeOffset>(
    name: "UpdatedAtUtc",
    table: "FaireOrderSyncStates",
    type: "datetimeoffset",
    nullable: false,
    defaultValue: new DateTimeOffset(...));
```

### Step 3: Corrected AddFaireSyncState Migration

Updated `20261216150000_AddFaireSyncState.cs` to include all columns from the start:
- Added CreatedAtUtc column
- Added UpdatedAtUtc column
- Changed LastErrorMessage from nvarchar(max) to nvarchar(2000)

### Step 4: Regenerated Designer and ModelSnapshot

Scaffolded a temporary migration to generate correct Designer and ModelSnapshot, then:
1. Deleted temporary migration .cs file
2. Renamed Designer to match AddFaireSyncState
3. Updated Designer class name and Migration attribute

### Step 5: Verified Model Sync

```powershell
dotnet ef migrations has-pending-model-changes
# Output: No changes have been made to the model since the last migration.
```

✅ Build passes with -warnaserror  
✅ No pending model changes  
✅ EF validation enabled

---

## Configuration Source

**File:** `src/PenguinPlank.Infrastructure/Wholesale/FaireOrderConfiguration.cs`

```csharp
internal sealed class FaireOrderSyncStateConfiguration : IEntityTypeConfiguration<FaireOrderSyncState>
{
    public void Configure(EntityTypeBuilder<FaireOrderSyncState> builder)
    {
        builder.ToTable("FaireOrderSyncStates");
        builder.Property(state => state.LastErrorMessage).HasMaxLength(2000);
    }
}
```

**Note:** CreatedAtUtc and UpdatedAtUtc are configured globally for all Entity-derived classes via DbContext conventions.

---

## Changes Inherited from Shopify Branch

**None detected in this correction.**

The model snapshot already included all changes from PR #73 (feature/shopify-auto-sync):
- ShopifyOrders.CustomerName column (from AddShopifyOrderCustomerName migration)
- MetaConnections table (from AddSocialPublishing migration)
- All social publishing entities

The only out-of-sync issue was in the FaireOrderSyncStates table definition.

---

## Final Verification

```powershell
# No pending changes
dotnet ef migrations has-pending-model-changes
# Output: No changes have been made to the model since the last migration.

# Build passes
dotnet build -c Debug -warnaserror
# Output: Build succeeded. 0 Warning(s) 0 Error(s)

# Migration list
Get-ChildItem src\PenguinPlank.Infrastructure\Persistence\Migrations -Filter "*.cs" | 
  Where-Object { $_.Name -match '^\d{14}' } | 
  Sort-Object Name | 
  Select-Object -Last 3 Name

# Output:
# 20261215170323_AddSocialPublishing.cs
# 20261216144108_AddShopifyOrderCustomerName.cs
# 20261216150000_AddFaireSyncState.cs
```

---

## Corrected Files

1. **20261216150000_AddFaireSyncState.cs** — Migration Up() includes all 7 columns
2. **20261216150000_AddFaireSyncState.Designer.cs** — Generated Designer with correct model snapshot
3. **PenguinPlankDbContextModelSnapshot.cs** — Updated with complete FaireOrderSyncState entity configuration

---

## Ready for Database Update

The corrected migration is ready to apply:

```powershell
# Set connection string to test database
$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=PenguinPlank_FaireTest;Trusted_Connection=True;MultipleActiveResultSets=true"

# Apply migration
dotnet ef database update --project src\PenguinPlank.Infrastructure --startup-project src\PenguinPlank.Api
```

**Expected result:** FaireOrderSyncStates table created with all 7 columns, no subsequent ALTER COLUMN or ADD COLUMN operations needed.
