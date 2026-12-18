# Order Removal and Exclusion - Design Document

**Feature**: Owner-only order removal with safe deletion and planning exclusion  
**Date**: 2026-12-18  
**Status**: Design Phase

---

## Overview

This feature provides the Owner with controlled mechanisms to remove test orders, correct accidental imports, and exclude orders from planning demand calculations while preserving historical records. The design addresses three distinct use cases:

1. **Development cleanup**: Script-based removal of synthetic test data with safety checks
2. **Accidental import removal**: UI-driven deletion of mistaken imports that have no fulfillment history
3. **Planning exclusion**: Non-destructive removal from demand calculations while preserving workshop and fulfillment history

The solution introduces an `ExcludedOrders` audit table, extends existing domain entities and application boundaries, adds new API endpoints with Owner authorization, and updates UI components across Order Processing and All Orders views.

---

## Architecture

### Layered Design

The implementation follows the established clean architecture pattern:

**Domain Layer** (`PenguinPlank.Domain.Wholesale`):
- New `ExcludedOrder` entity for audit trail
- No changes to existing `FaireOrder` or `FaireOrderLine` entities

**Application Layer** (`PenguinPlank.Application.Wholesale`):
- Extend `IFaireOrderCatalog` interface with removal/exclusion operations
- New removal eligibility and planning impact calculation logic
- Authorization enforcement at use case boundaries

**Infrastructure Layer** (`PenguinPlank.Infrastructure.Wholesale`):
- EF Core configuration for `ExcludedOrder` table
- Database migration for schema addition
- Updated sync service deduplication logic to respect exclusion list
- Repository implementation for removal, exclusion, and restoration operations

**API Layer** (`PenguinPlank.Api.Endpoints`):
- New Owner-only endpoints: `DELETE /orders/{orderId}`, `POST /orders/{orderId}/exclude`, `POST /orders/{orderId}/restore`
- New query endpoint: `GET /orders/{orderId}/removal-info` for eligibility and impact
- Antiforgery and authorization enforcement

**Web Layer** (`PenguinPlank.Web`):
- Updated `UnifiedOrders` to filter excluded orders by default
- New UI components for removal/exclusion/restoration actions
- Confirmation dialogs with planning impact display
- "Excluded" badge rendering on All Orders list

### Cross-Cutting Concerns

**Authorization**: All removal, exclusion, and restoration operations require the `Owner` role. The API enforces this through the `OwnerOnly` authorization policy. UI components conditionally render based on the authenticated user's role.

**Audit Trail**: The `ExcludedOrders` table captures who excluded an order, when, and optionally why. Removal operations are logged through existing application logging infrastructure with structured event data.

**Data Integrity**: Removal eligibility checks prevent deletion of orders with dependent history. All database operations use transactions to ensure atomicity. EF Core's row versioning (`RowVersion`) provides optimistic concurrency control.

---

## Components and Interfaces

### Domain Entities

#### ExcludedOrder (New)

```csharp
namespace PenguinPlank.Domain.Wholesale;

/// <summary>
/// An order excluded from planning demand calculations. The exclusion persists across
/// marketplace syncs, preventing re-import. The order and its lines remain intact for
/// historical record-keeping.
/// </summary>
public sealed class ExcludedOrder : VersionedEntity
{
    /// <summary>Gets or sets the excluded order.</summary>
    public Guid FaireOrderId { get; set; }
    
    /// <summary>Gets or sets when the order was excluded from planning.</summary>
    public DateTimeOffset ExcludedAtUtc { get; set; }
    
    /// <summary>Gets or sets who excluded the order (FK to AppUser).</summary>
    public Guid ExcludedByUserId { get; set; }
    
    /// <summary>Gets or sets the optional reason for exclusion.</summary>
    public string? Reason { get; set; }
}
```

**Rationale**: Separate audit table preserves who/when/why while keeping the base `FaireOrder` entity unchanged. This aligns with the existing pattern where entities inherit from `VersionedEntity` for concurrency control.

### Application Layer Interfaces

#### Extended IFaireOrderCatalog

```csharp
public interface IFaireOrderCatalog
{
    // ... existing methods ...
    
    /// <summary>
    /// Gets removal eligibility and planning impact for an order. Returns the number of units
    /// and variants affected, whether the order has workshop or fulfillment history, and
    /// whether removal is allowed.
    /// </summary>
    Task<Result<OrderRemovalInfo>> GetRemovalInfoAsync(Guid orderId, CancellationToken cancellationToken);
    
    /// <summary>
    /// Removes an order and its lines from the database. Removal is blocked if the order has
    /// workshop history (ProductionPlans, ProductionBatches), fulfillment history
    /// (ShippedAtUtc set, Shopify link), or is already excluded. When
    /// <paramref name="excludeAfterRemoval"/> is true, the order is added to the exclusion
    /// list to prevent re-import on future syncs.
    /// </summary>
    Task<Result> RemoveOrderAsync(Guid orderId, bool excludeAfterRemoval, string eTag, CancellationToken cancellationToken);
    
    /// <summary>
    /// Excludes an order from planning demand calculations. The order and lines remain intact;
    /// only demand queries will skip this order. The exclusion persists across syncs.
    /// </summary>
    Task<Result> ExcludeOrderAsync(Guid orderId, string? reason, string eTag, CancellationToken cancellationToken);
    
    /// <summary>
    /// Restores an excluded order to active planning. The order becomes visible in demand
    /// calculations immediately.
    /// </summary>
    Task<Result> RestoreOrderAsync(Guid orderId, string eTag, CancellationToken cancellationToken);
}
```

#### OrderRemovalInfo (New View Model)

```csharp
namespace PenguinPlank.Application.Wholesale;

/// <summary>
/// Removal eligibility and planning impact for an order.
/// </summary>
/// <param name="CanRemove">Whether the order can be safely removed (no dependent history).</param>
/// <param name="HasWorkshopHistory">Whether the order has ProductionPlans or ProductionBatches.</param>
/// <param name="HasFulfillmentHistory">Whether the order is shipped or linked to Shopify.</param>
/// <param name="IsExcluded">Whether the order is currently excluded from planning.</param>
/// <param name="AffectedUnits">Total units across all order lines.</param>
/// <param name="AffectedVariants">List of variant labels and quantities that will be removed from demand.</param>
/// <param name="Marketplace">Order source (Faire, Etsy, Willaphant).</param>
/// <param name="OrderNumber">The marketplace's order number.</param>
public sealed record OrderRemovalInfo(
    bool CanRemove,
    bool HasWorkshopHistory,
    bool HasFulfillmentHistory,
    bool IsExcluded,
    int AffectedUnits,
    IReadOnlyList<VariantImpact> AffectedVariants,
    string Marketplace,
    string OrderNumber);

/// <summary>
/// The planning impact on a single variant.
/// </summary>
/// <param name="VariantLabel">Human-readable variant label (e.g., "Walnut Cutting Board - Medium").</param>
/// <param name="Quantity">Units of this variant in the order.</param>
public sealed record VariantImpact(string VariantLabel, int Quantity);
```

### Infrastructure Implementation

#### ExcludedOrderConfiguration

```csharp
namespace PenguinPlank.Infrastructure.Wholesale;

internal sealed class ExcludedOrderConfiguration : IEntityTypeConfiguration<ExcludedOrder>
{
    public void Configure(EntityTypeBuilder<ExcludedOrder> builder)
    {
        builder.ToTable("ExcludedOrders");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.FaireOrderId).IsRequired();
        builder.Property(e => e.ExcludedAtUtc).IsRequired();
        builder.Property(e => e.ExcludedByUserId).IsRequired();
        builder.Property(e => e.Reason).HasMaxLength(500);
        
        // Unique constraint: one exclusion per order
        builder.HasIndex(e => e.FaireOrderId).IsUnique();
        
        // FK to FaireOrders (Restrict delete behavior - exclusion should not cascade delete order)
        builder.HasOne<FaireOrder>()
            .WithMany()
            .HasForeignKey(e => e.FaireOrderId)
            .OnDelete(DeleteBehavior.Restrict);
        
        // FK to AppUser (Restrict delete - audit trail preserved even if user deleted)
        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(e => e.ExcludedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
```

#### Removal Eligibility Check

The infrastructure implementation will query for dependent records:

```csharp
// Pseudo-code for eligibility check in FaireOrderRepository

public async Task<Result<OrderRemovalInfo>> GetRemovalInfoAsync(Guid orderId, CancellationToken cancellationToken)
{
    FaireOrder? order = await _context.FaireOrders
        .Include(o => o.Lines)
        .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
    
    if (order is null)
        return Result.Failure<OrderRemovalInfo>(ErrorCode.NotFound, "Order not found.");
    
    // Check workshop history
    bool hasProductionPlans = await _context.ProductionPlans
        .AnyAsync(pp => pp.FaireOrderId == orderId, cancellationToken);
    
    bool hasProductionBatches = await _context.ProductionBatches
        .AnyAsync(pb => pb.FaireOrderId == orderId, cancellationToken);
    
    bool hasWorkshopHistory = hasProductionPlans || hasProductionBatches;
    
    // Check fulfillment history
    bool hasFulfillmentHistory = order.ShippedAtUtc != null || order.ShopifyOrderReference != null;
    
    // Check exclusion status
    bool isExcluded = await _context.ExcludedOrders
        .AnyAsync(e => e.FaireOrderId == orderId, cancellationToken);
    
    bool canRemove = !hasWorkshopHistory && !hasFulfillmentHistory && !isExcluded;
    
    // Calculate planning impact
    var variantImpacts = await (from line in _context.FaireOrderLines
                               join variant in _context.ProductVariants on line.VariantId equals variant.Id into vj
                               from variant in vj.DefaultIfEmpty()
                               where line.FaireOrderId == orderId && line.VariantId != null
                               select new VariantImpact(variant.Label, line.Quantity))
                               .ToListAsync(cancellationToken);
    
    int totalUnits = order.Lines.Sum(l => l.Quantity);
    
    return Result.Success(new OrderRemovalInfo(
        canRemove,
        hasWorkshopHistory,
        hasFulfillmentHistory,
        isExcluded,
        totalUnits,
        variantImpacts,
        order.Source.ToString(),
        order.OrderNumber));
}
```

#### Removal Implementation

```csharp
// Pseudo-code for order removal in FaireOrderRepository

public async Task<Result> RemoveOrderAsync(Guid orderId, bool excludeAfterRemoval, string eTag, CancellationToken cancellationToken)
{
    using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
    
    try
    {
        FaireOrder? order = await _context.FaireOrders
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        
        if (order is null)
            return Result.Failure(ErrorCode.NotFound, "Order not found.");
        
        // Verify ETag for concurrency
        if (!MatchesETag(order, eTag))
            return Result.Failure(ErrorCode.PreconditionFailed, "Order was modified by another user.");
        
        // Re-verify eligibility (double-check in case of race condition)
        var eligibility = await GetRemovalInfoAsync(orderId, cancellationToken);
        if (!eligibility.Value.CanRemove)
            return Result.Failure(ErrorCode.Validation, 
                "Cannot remove order. It has workshop or fulfillment history, or is already excluded.");
        
        // Remove from review queue if present (not shown in requirements, but likely needed)
        // ... implementation depends on review queue structure ...
        
        // Add to exclusion list if requested
        if (excludeAfterRemoval)
        {
            var exclusion = new ExcludedOrder
            {
                FaireOrderId = orderId,
                ExcludedAtUtc = _timeProvider.GetUtcNow(),
                ExcludedByUserId = _actorContext.UserId,
                Reason = "Removed and excluded to prevent re-import"
            };
            _context.ExcludedOrders.Add(exclusion);
        }
        
        // Delete order lines (cascade is configured as Restrict, so explicit delete)
        _context.FaireOrderLines.RemoveRange(
            _context.FaireOrderLines.Where(line => line.FaireOrderId == orderId));
        
        // Delete order
        _context.FaireOrders.Remove(order);
        
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        
        // Log the removal
        _logger.LogInformation("Order {OrderId} ({Marketplace} #{OrderNumber}) removed by {UserId}. Excluded: {Excluded}",
            orderId, order.Source, order.OrderNumber, _actorContext.UserId, excludeAfterRemoval);
        
        return Result.Success();
    }
    catch (Exception ex)
    {
        await transaction.RollbackAsync(cancellationToken);
        _logger.LogError(ex, "Failed to remove order {OrderId}", orderId);
        return Result.Failure(ErrorCode.DatabaseError, "Failed to remove order.");
    }
}
```

#### Exclusion Implementation

```csharp
// Pseudo-code for order exclusion in FaireOrderRepository

public async Task<Result> ExcludeOrderAsync(Guid orderId, string? reason, string eTag, CancellationToken cancellationToken)
{
    FaireOrder? order = await _context.FaireOrders
        .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
    
    if (order is null)
        return Result.Failure(ErrorCode.NotFound, "Order not found.");
    
    if (!MatchesETag(order, eTag))
        return Result.Failure(ErrorCode.PreconditionFailed, "Order was modified by another user.");
    
    // Check if already excluded
    bool alreadyExcluded = await _context.ExcludedOrders
        .AnyAsync(e => e.FaireOrderId == orderId, cancellationToken);
    
    if (alreadyExcluded)
        return Result.Failure(ErrorCode.Validation, "Order is already excluded from planning.");
    
    var exclusion = new ExcludedOrder
    {
        FaireOrderId = orderId,
        ExcludedAtUtc = _timeProvider.GetUtcNow(),
        ExcludedByUserId = _actorContext.UserId,
        Reason = reason
    };
    
    _context.ExcludedOrders.Add(exclusion);
    await _context.SaveChangesAsync(cancellationToken);
    
    _logger.LogInformation("Order {OrderId} ({Marketplace} #{OrderNumber}) excluded from planning by {UserId}. Reason: {Reason}",
        orderId, order.Source, order.OrderNumber, _actorContext.UserId, reason ?? "(none)");
    
    return Result.Success();
}
```

#### Restoration Implementation

```csharp
// Pseudo-code for order restoration in FaireOrderRepository

public async Task<Result> RestoreOrderAsync(Guid orderId, string eTag, CancellationToken cancellationToken)
{
    FaireOrder? order = await _context.FaireOrders
        .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
    
    if (order is null)
        return Result.Failure(ErrorCode.NotFound, "Order not found.");
    
    if (!MatchesETag(order, eTag))
        return Result.Failure(ErrorCode.PreconditionFailed, "Order was modified by another user.");
    
    ExcludedOrder? exclusion = await _context.ExcludedOrders
        .FirstOrDefaultAsync(e => e.FaireOrderId == orderId, cancellationToken);
    
    if (exclusion is null)
        return Result.Failure(ErrorCode.Validation, "Order is not excluded.");
    
    _context.ExcludedOrders.Remove(exclusion);
    await _context.SaveChangesAsync(cancellationToken);
    
    _logger.LogInformation("Order {OrderId} ({Marketplace} #{OrderNumber}) restored to active planning by {UserId}",
        orderId, order.Source, order.OrderNumber, _actorContext.UserId);
    
    return Result.Success();
}
```

### Sync Service Updates

Each marketplace sync service (Faire, Etsy, Willaphant) must check the exclusion list before importing orders:

```csharp
// Pseudo-code for FaireOrderSyncService deduplication

public async Task<Result<FaireOrderRefreshResult>> RefreshAsync(ActorContext actor, CancellationToken cancellationToken)
{
    // ... fetch orders from Faire API ...
    
    foreach (var apiOrder in apiOrders)
    {
        // Check if order is excluded
        bool isExcluded = await _context.ExcludedOrders
            .AnyAsync(e => e.FaireOrder.OrderNumber == apiOrder.OrderNumber 
                        && e.FaireOrder.Source == OrderSource.Faire, 
                   cancellationToken);
        
        if (isExcluded)
        {
            _logger.LogInformation("Skipping excluded Faire order #{OrderNumber}", apiOrder.OrderNumber);
            continue;
        }
        
        // ... existing import logic ...
    }
}
```

**Note**: The existing sync services use order number and source as the deduplication key. The exclusion check must use the same key to match correctly.

---

## Data Models

### Database Schema

#### ExcludedOrders Table

| Column | Type | Constraints | Description |
|--------|------|-------------|-------------|
| `Id` | `uniqueidentifier` | PK, NOT NULL | Primary key |
| `FaireOrderId` | `uniqueidentifier` | FK (FaireOrders), UNIQUE, NOT NULL | The excluded order |
| `ExcludedAtUtc` | `datetimeoffset` | NOT NULL | When the order was excluded |
| `ExcludedByUserId` | `uniqueidentifier` | FK (AspNetUsers), NOT NULL | Who excluded the order |
| `Reason` | `nvarchar(500)` | NULL | Optional exclusion reason |
| `CreatedAtUtc` | `datetimeoffset` | NOT NULL | Record creation timestamp |
| `UpdatedAtUtc` | `datetimeoffset` | NOT NULL | Record update timestamp |
| `RowVersion` | `rowversion` | NOT NULL | Concurrency token |

**Indexes**:
- Unique index on `FaireOrderId` (enforces one exclusion per order)
- FK index on `ExcludedByUserId` (query performance for audit)

**Foreign Keys**:
- `FaireOrderId` → `FaireOrders.Id` (ON DELETE RESTRICT)
- `ExcludedByUserId` → `AspNetUsers.Id` (ON DELETE RESTRICT)

**Rationale**: The unique constraint on `FaireOrderId` prevents duplicate exclusions. The `Reason` column is optional to allow quick exclusions without requiring text entry. Both foreign keys use `RESTRICT` to preserve audit trail even if the order or user is deleted.

### Migration Script

```sql
-- Create ExcludedOrders table
CREATE TABLE [dbo].[ExcludedOrders] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY DEFAULT NEWID(),
    [FaireOrderId] uniqueidentifier NOT NULL,
    [ExcludedAtUtc] datetimeoffset NOT NULL,
    [ExcludedByUserId] uniqueidentifier NOT NULL,
    [Reason] nvarchar(500) NULL,
    [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT SYSUTCDATETIME(),
    [UpdatedAtUtc] datetimeoffset NOT NULL DEFAULT SYSUTCDATETIME(),
    [RowVersion] rowversion NOT NULL,
    
    CONSTRAINT [FK_ExcludedOrders_FaireOrders] 
        FOREIGN KEY ([FaireOrderId]) REFERENCES [dbo].[FaireOrders]([Id]),
    
    CONSTRAINT [FK_ExcludedOrders_Users] 
        FOREIGN KEY ([ExcludedByUserId]) REFERENCES [dbo].[AspNetUsers]([Id])
);

-- Unique index on FaireOrderId
CREATE UNIQUE INDEX [IX_ExcludedOrders_FaireOrderId] 
    ON [dbo].[ExcludedOrders]([FaireOrderId]);

-- Index on ExcludedByUserId for audit queries
CREATE INDEX [IX_ExcludedOrders_ExcludedByUserId] 
    ON [dbo].[ExcludedOrders]([ExcludedByUserId]);
```

### Planning Demand Query Changes

All queries that calculate planning demand must exclude `ExcludedOrders`. The primary location is `UnifiedOrders.FromImported`:

```csharp
// Updated UnifiedOrders.FromImported to filter excluded orders

public static async Task<IReadOnlyList<UnifiedOrder>> FromImportedAsync(
    IReadOnlyList<FaireOrderResponse>? orders,
    IReadOnlyList<Guid> excludedOrderIds)
{
    if (orders is null)
    {
        return [];
    }

    return
    [
        .. orders
            .Where(order => order.ShippedAtUtc is null && !excludedOrderIds.Contains(order.Id))
            .Select(order =>
            {
                // ... existing mapping logic ...
            }),
    ];
}
```

**Alternative**: Pass exclusion status as a property on `FaireOrderResponse` to avoid a separate collection:

```csharp
public sealed record FaireOrderResponse(
    // ... existing properties ...
    bool IsExcluded = false);
```

The repository query would include the exclusion check:

```csharp
var orders = await (from order in _context.FaireOrders
                   where order.ShippedAtUtc == null
                   select new FaireOrderResponse(
                       // ... properties ...
                       IsExcluded = _context.ExcludedOrders.Any(e => e.FaireOrderId == order.Id)))
                   .ToListAsync(cancellationToken);
```

Then the filter becomes:

```csharp
.Where(order => order.ShippedAtUtc is null && !order.IsExcluded)
```

**Recommendation**: Use the second approach (add `IsExcluded` to response) for cleaner separation and easier testing.

---

## Error Handling

### Error Codes

| Code | Scenario | HTTP Status | Message |
|------|----------|-------------|---------|
| `Forbidden` | Non-Owner attempts removal/exclusion | 403 | "Only the Owner can remove or exclude orders." |
| `NotFound` | Order ID doesn't exist | 404 | "Order not found." |
| `PreconditionFailed` | ETag mismatch (concurrent modification) | 412 | "Order was modified by another user. Refresh and try again." |
| `Validation` | Removal blocked by history | 400 | "Cannot remove order. It has workshop or fulfillment history. Use 'Exclude from Planning' instead." |
| `Validation` | Already excluded | 400 | "Order is already excluded from planning." |
| `Validation` | Not excluded (restore attempt) | 400 | "Order is not excluded." |
| `DatabaseError` | Transaction failure | 500 | "Failed to remove order. Please try again." |

### Client-Side Error Handling

**Removal Blocked**: When `GetRemovalInfoAsync` returns `CanRemove = false`, the UI shows "Exclude from Planning" instead of "Remove from Plank HQ".

**Concurrent Modification**: On 412 response, the UI displays: "This order was modified by another user. The page will refresh with the latest data." Then automatically refreshes the order view.

**Network Failure**: Standard retry with exponential backoff for transient errors (503, timeout). After 3 retries, display: "Unable to complete the action. Please check your connection and try again."

**Unexpected Errors**: Log structured error details to browser console and display user-friendly message: "Something went wrong. Please refresh the page and try again."

---

## Testing Strategy

This feature is **not suitable for property-based testing** because:
- It involves database operations with side effects (deletion, exclusion)
- It tests infrastructure wiring (authorization, transactions, FK constraints)
- It tests UI rendering and user interactions
- Behavior doesn't vary meaningfully with input (eligibility is deterministic)

Instead, the testing strategy uses:

### Unit Tests

**Domain Logic**:
- Removal eligibility rules (no history → can remove, has history → cannot remove)
- Planning impact calculation (count units, group by variant)
- Exclusion status determination

**Example tests**:
- Order with no history is eligible for removal
- Order with ShippedAtUtc set is not eligible for removal
- Order with Shopify link is not eligible for removal
- Order with ProductionPlans is not eligible for removal
- Order with ProductionBatches is not eligible for removal
- Excluded order is not eligible for removal
- Planning impact calculation sums units correctly
- Planning impact groups variants correctly

### Integration Tests

**Database Operations**:
- Remove order succeeds when eligible
- Remove order fails when order has workshop history
- Remove order fails when order has fulfillment history
- Remove order with exclusion adds entry to ExcludedOrders table
- Exclude order creates ExcludedOrders record
- Exclude already-excluded order fails
- Restore excluded order removes ExcludedOrders record
- Restore non-excluded order fails
- Concurrent removal attempts (ETag conflict)
- Transaction rollback on error

**Sync Service**:
- Faire sync skips excluded orders
- Etsy sync skips excluded orders
- Willaphant sync skips excluded orders
- Removed order (without exclusion) is re-imported on next sync
- Excluded order is not re-imported on next sync

**Planning Demand**:
- UnifiedOrders.FromImported filters excluded orders
- Order deadlines query excludes excluded orders
- Demand calculations exclude excluded orders

### UI Component Tests

**Order Detail Page** (using bUnit):
- Owner sees "Remove from Plank HQ" button for eligible orders
- Owner sees "Exclude from Planning" button for ineligible orders
- Owner sees "Restore to Planning" button for excluded orders
- Non-Owner doesn't see any removal/exclusion buttons
- Clicking removal opens confirmation dialog with correct data
- Clicking exclusion opens confirmation dialog
- Confirmation dialog displays planning impact correctly
- Successful removal updates UI state
- Error displays user-friendly message

**All Orders List**:
- Excluded orders show "Excluded" badge
- Excluded orders are hidden by default
- "Show excluded orders" checkbox toggles visibility
- Filtering, sorting, searching work correctly with excluded orders

### End-to-End Browser Tests (Playwright)

**Critical workflows**:
- Owner removes an eligible test order successfully
- Owner attempts removal of shipped order, sees error, uses exclusion instead
- Owner excludes order, verifies it disappears from Order Planning
- Owner restores excluded order, verifies it reappears in Order Planning
- Faire sync after removal re-imports the order
- Faire sync after exclusion skips the order

### Development Cleanup Script Tests

**Script validation**:
- Dry-run mode shows affected records without deletion
- Script detects orders with workshop history and warns
- Script detects orders with fulfillment history and warns
- Script requires explicit confirmation for live mode
- Deletion transaction succeeds for eligible orders
- Deletion transaction rolls back on error
- Script verifies deletion succeeded

### Test Data Strategy

Use synthetic test orders with known characteristics:
- Order with no history (eligible for removal)
- Order with ShippedAtUtc set (not eligible)
- Order with Shopify link (not eligible)
- Order with ProductionPlans (not eligible)
- Order with ProductionBatches (not eligible)
- Order that's already excluded

Create these in test fixtures, seed before tests, clean up after.

---

## API Endpoints

### GET /api/v1/orders/{orderId}/removal-info

**Authorization**: Owner only  
**Description**: Get removal eligibility and planning impact for an order

**Response** (200 OK):
```json
{
  "canRemove": true,
  "hasWorkshopHistory": false,
  "hasFulfillmentHistory": false,
  "isExcluded": false,
  "affectedUnits": 5,
  "affectedVariants": [
    {
      "variantLabel": "Walnut Cutting Board - Medium",
      "quantity": 3
    },
    {
      "variantLabel": "Cherry Serving Spoon - Large",
      "quantity": 2
    }
  ],
  "marketplace": "Faire",
  "orderNumber": "PO-12345"
}
```

**Error responses**:
- 403 Forbidden: Non-Owner user
- 404 Not Found: Order doesn't exist

---

### DELETE /api/v1/orders/{orderId}

**Authorization**: Owner only  
**Headers**: `If-Match: <etag>` (required)  
**Query Parameters**: 
- `exclude` (boolean, optional): If true, adds order to exclusion list to prevent re-import

**Description**: Remove an order and its lines from the database

**Success Response** (204 No Content)

**Error responses**:
- 400 Bad Request: Order has workshop/fulfillment history or is already excluded
- 403 Forbidden: Non-Owner user
- 404 Not Found: Order doesn't exist
- 412 Precondition Failed: ETag mismatch (concurrent modification)
- 500 Internal Server Error: Transaction failure

---

### POST /api/v1/orders/{orderId}/exclude

**Authorization**: Owner only  
**Headers**: 
- `If-Match: <etag>` (required)
- Antiforgery token (required)

**Request Body**:
```json
{
  "reason": "Accidental duplicate import" // optional
}
```

**Description**: Exclude an order from planning demand calculations

**Success Response** (204 No Content)

**Error responses**:
- 400 Bad Request: Order is already excluded
- 403 Forbidden: Non-Owner user
- 404 Not Found: Order doesn't exist
- 412 Precondition Failed: ETag mismatch
- 500 Internal Server Error: Database error

---

### POST /api/v1/orders/{orderId}/restore

**Authorization**: Owner only  
**Headers**: 
- `If-Match: <etag>` (required)
- Antiforgery token (required)

**Description**: Restore an excluded order to active planning

**Success Response** (204 No Content)

**Error responses**:
- 400 Bad Request: Order is not excluded
- 403 Forbidden: Non-Owner user
- 404 Not Found: Order doesn't exist
- 412 Precondition Failed: ETag mismatch
- 500 Internal Server Error: Database error

---

## UI Components

### Order Detail Page (Order Processing View)

**New Actions Section** (Owner-only, appears after order header):

```
┌─────────────────────────────────────────────┐
│ Order Actions                               │
├─────────────────────────────────────────────┤
│ [Remove from Plank HQ] [Exclude from Planning] │  ← Conditional rendering
└─────────────────────────────────────────────┘
```

**Conditional Rendering Logic**:
- If order `IsExcluded`: Show "Restore to Planning" button only
- Else if order `CanRemove`: Show "Remove from Plank HQ" button
- Else: Show "Exclude from Planning" button

**Remove from Plank HQ Dialog**:

```
┌────────────────────────────────────────────────────────┐
│ Remove Order from Plank HQ                             │
├────────────────────────────────────────────────────────┤
│ You are about to permanently remove this order:        │
│                                                        │
│ Faire Order #PO-12345                                  │
│ Ordered: January 15, 2026                              │
│                                                        │
│ Planning Impact:                                       │
│ • 3 units of Walnut Cutting Board - Medium            │
│ • 2 units of Cherry Serving Spoon - Large             │
│ Total: 5 units across 2 variants                       │
│                                                        │
│ ⚠ This order will be re-imported if it appears in      │
│   future marketplace syncs.                            │
│                                                        │
│ [Remove and Exclude] [Remove Only] [Cancel]           │
└────────────────────────────────────────────────────────┘
```

**Exclude from Planning Dialog**:

```
┌────────────────────────────────────────────────────────┐
│ Exclude Order from Planning                            │
├────────────────────────────────────────────────────────┤
│ This order will be excluded from planning demand       │
│ calculations. All workshop and fulfillment history     │
│ will be preserved.                                     │
│                                                        │
│ Faire Order #PO-12345                                  │
│ Ordered: January 15, 2026                              │
│ Status: Shipped on January 20, 2026                    │
│                                                        │
│ Planning Impact:                                       │
│ • 3 units of Walnut Cutting Board - Medium            │
│ • 2 units of Cherry Serving Spoon - Large             │
│ Total: 5 units will be removed from demand             │
│                                                        │
│ Reason (optional):                                     │
│ [________________________________]                      │
│                                                        │
│ ℹ You can restore this order later from the Order      │
│   Processing page.                                     │
│                                                        │
│ [Exclude from Planning] [Cancel]                       │
└────────────────────────────────────────────────────────┘
```

**Restore to Planning Dialog**:

```
┌────────────────────────────────────────────────────────┐
│ Restore Order to Active Planning                       │
├────────────────────────────────────────────────────────┤
│ This order will become active in planning demand       │
│ calculations immediately.                              │
│                                                        │
│ Faire Order #PO-12345                                  │
│ Currently excluded from planning                       │
│                                                        │
│ [Restore to Planning] [Cancel]                         │
└────────────────────────────────────────────────────────┘
```

### All Orders List

**Excluded Order Badge**:

Each excluded order displays a badge next to its order number:

```
Faire  #PO-12345 [Excluded]  Acme Retail  Due Jan 25
```

**Filter Control** (top of page):

```
Show: [All Orders ▾] [Marketplace: All ▾] ☐ Show excluded orders
```

When "Show excluded orders" is checked, excluded orders appear in the list with the badge. When unchecked (default), excluded orders are hidden entirely.

### Success Messages

**After Removal**:
```
✓ Order #PO-12345 removed from Plank HQ. It will be re-imported if it appears in future syncs.
```

**After Removal with Exclusion**:
```
✓ Order #PO-12345 removed and excluded from planning. It will not be re-imported.
```

**After Exclusion**:
```
✓ Order #PO-12345 excluded from planning. Workshop and fulfillment history preserved.
```

**After Restoration**:
```
✓ Order #PO-12345 restored to active planning.
```

---

## Development Cleanup Script

A PowerShell script for one-time cleanup of synthetic test data:

**Script: `Remove-TestOrders.ps1`**

```powershell
<#
.SYNOPSIS
Removes synthetic test orders from the database with safety checks.

.DESCRIPTION
This script inspects and optionally removes test orders by their IDs. It shows
exactly what will be deleted (orders, lines, review items) and warns about orders
with dependent history (Shopify links, shipments, production plans). It defaults
to dry-run mode and requires explicit confirmation for deletion.

.PARAMETER OrderIds
Array of order GUIDs to remove.

.PARAMETER ConnectionString
SQL Server connection string. If not provided, reads from appsettings.Development.json.

.PARAMETER WhatIf
Dry-run mode (default). Shows what would be deleted without making changes.

.PARAMETER Confirm
Requires explicit confirmation before deletion.

.EXAMPLE
.\Remove-TestOrders.ps1 -OrderIds @("guid1", "guid2") -WhatIf

.EXAMPLE
.\Remove-TestOrders.ps1 -OrderIds @("guid1", "guid2") -Confirm
#>

param(
    [Parameter(Mandatory=$true)]
    [string[]]$OrderIds,
    
    [string]$ConnectionString,
    
    [switch]$WhatIf = $true,
    
    [switch]$Confirm
)

# ... script implementation ...

# 1. Load order details and dependent history
# 2. Display summary table
# 3. Warn about orders with history
# 4. Require confirmation if not -WhatIf
# 5. Execute deletion in transaction
# 6. Verify success
```

**Safety Features**:
- Defaults to dry-run mode (`-WhatIf`)
- Shows exact records before deletion
- Warns about orders with workshop/fulfillment history
- Uses database transaction with rollback on error
- Verifies deletion succeeded
- Logs all actions

---

## Implementation Notes

### Database Migration Naming

Follow EF Core migration naming convention:
```
Add-Migration AddExcludedOrdersTable
```

### Logging Structure

Use structured logging for audit trail:

```csharp
_logger.LogInformation(
    "Order {OrderId} ({Marketplace} #{OrderNumber}) {Action} by {UserId}. Reason: {Reason}",
    orderId, 
    marketplace, 
    orderNumber, 
    action, // "removed", "excluded", "restored"
    userId, 
    reason ?? "(none)");
```

### Performance Considerations

**Exclusion Check in Queries**: The `ExcludedOrders` table will be small (dozens to hundreds of rows max). The unique index on `FaireOrderId` makes lookups O(log n). The join/subquery pattern in demand queries is acceptable:

```sql
WHERE NOT EXISTS (SELECT 1 FROM ExcludedOrders WHERE FaireOrderId = FO.Id)
```

If performance becomes an issue (unlikely), consider denormalizing with an `IsExcluded` bit column on `FaireOrders` and updating it via trigger or application logic.

**Removal Transaction**: The removal operation deletes lines and the order in one transaction. For typical orders (5-20 lines), this is fast. For pathological cases (hundreds of lines), the transaction may hold locks briefly but should still complete in <1s.

### Authorization Pattern

All endpoints use the existing `OwnerOnly` authorization policy. No new policy needed:

```csharp
group.MapDelete("/{orderId:guid}", RemoveOrderAsync)
    .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);
```

UI components check `ActorContext.Role == Role.Owner` to conditionally render.

### Concurrency Control

All mutation operations require an `If-Match` ETag header with the order's `RowVersion`. This prevents lost updates when two users modify the same order concurrently. The standard pattern is already established in `FaireOrderEndpoints.WithIfMatchAsync`.

### Idempotency

Removal, exclusion, and restoration are idempotent at the HTTP level:
- Removing a non-existent order → 404 (safe to retry)
- Excluding an already-excluded order → 400 with clear message (safe to retry after checking state)
- Restoring a non-excluded order → 400 with clear message (safe to retry after checking state)

No explicit idempotency keys are needed beyond ETag concurrency control.

---

## Open Questions and Decisions

### Question: Should removal also remove order from review queue?

**Decision**: Yes. If an order is removed, it should also be removed from any review workflows. The implementation will need to identify the review queue structure (likely a separate table or flag) and clear it during removal.

### Question: Should there be a UI to view all excluded orders in one place?

**Decision**: Not in this phase. The "Show excluded orders" checkbox on All Orders is sufficient. A dedicated "Excluded Orders" page can be added later if needed.

### Question: Should bulk removal/exclusion be supported?

**Decision**: No, per requirements section 8.3 "Out of Scope". One order at a time keeps the confirmation flow simple and reduces risk of mistakes.

### Question: Should archived/historical orders be automatically excluded?

**Decision**: No. Exclusion is an explicit Owner action. Automatic exclusion based on age or status could hide orders unintentionally.

### Question: Can an excluded order be manually shipped or linked to Shopify?

**Decision**: Yes. Exclusion only affects planning demand calculations. All other operations (mapping lines, linking Shopify, marking shipped) remain available. This allows correcting data on excluded orders if needed.

### Question: What happens if a user excludes, then removes a Shopify order that's linked to a Faire order?

**Decision**: The Faire order's `ShopifyOrderReference` will become invalid (dangling reference). This is acceptable because the Faire order remains intact. If the Shopify order is re-imported, the link can be re-established. Consider adding a data integrity check script to identify dangling references if this becomes a concern.

---

## Deployment Checklist

1. ✓ Design review and approval
2. ✓ Database migration script created
3. ⬜ Domain entities and EF configuration implemented
4. ⬜ Application interfaces extended
5. ⬜ Infrastructure repository methods implemented
6. ⬜ API endpoints added with authorization
7. ⬜ Sync services updated
8. ⬜ UI components implemented
9. ⬜ Unit tests written and passing
10. ⬜ Integration tests written and passing
11. ⬜ Browser tests written and passing
12. ⬜ Development cleanup script tested
13. ⬜ Code review completed
14. ⬜ Database migration applied to development
15. ⬜ Manual smoke test with synthetic data
16. ⬜ PR merged
17. ⬜ Database migration applied to production
18. ⬜ Deployment verification

---

## References

- **Requirements**: `.kiro/specs/order-removal/requirements.md`
- **Existing Architecture**: `src/PenguinPlank.Domain/Wholesale/FaireOrder.cs`, `src/PenguinPlank.Application/Wholesale/FaireOrders.cs`
- **Authorization**: `src/PenguinPlank.Application/IdentityAdministration/Authorization/AuthorizationPolicyNames.cs`
- **Coding Standards**: `.kiro/steering/coding-standards.md`

---

**Design Status**: Complete  
**Next Phase**: Task Creation (tasks.md)
