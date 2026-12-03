using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Support;

/// <summary>
/// Inserts and reads the stock-ledger rows that the Phase B ledger integration tests arrange. Every
/// call uses its own short-lived context so no change tracker leaks between arrange and assert.
/// </summary>
internal sealed class LedgerTestData
{
    private readonly Func<PenguinPlankDbContext> _createContext;

    public LedgerTestData(Func<PenguinPlankDbContext> createContext)
    {
        _createContext = createContext;
    }

    public async Task<Guid> InsertLocationAsync(string? code = null)
    {
        await using PenguinPlankDbContext context = _createContext();
        var location = new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = code ?? $"LOC-{Guid.NewGuid():N}",
            Name = "Test location",
            Type = LocationType.Workshop,
        };
        context.Locations.Add(location);
        await context.SaveChangesAsync();
        return location.Id;
    }

    public async Task<Guid> InsertVariantAsync(TrackingMode mode, bool active = true)
    {
        await using PenguinPlankDbContext context = _createContext();
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = "Board",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"SKU-{Guid.NewGuid():N}",
            TrackingMode = mode,
            UnitOfMeasure = "each",
            ActiveFlag = active,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();
        return variant.Id;
    }

    public async Task<Guid> InsertPieceAsync(Guid variantId, Guid? currentLocationId = null, bool active = true)
    {
        await using PenguinPlankDbContext context = _createContext();
        var piece = new ProductPiece
        {
            Id = Guid.NewGuid(),
            VariantId = variantId,
            PieceCode = $"P-{Guid.NewGuid():N}",
            CurrentLocationId = currentLocationId,
            ActiveFlag = active,
        };
        context.ProductPieces.Add(piece);
        await context.SaveChangesAsync();
        return piece.Id;
    }

    public async Task InsertBalanceAsync(Guid variantId, Guid locationId, int quantity, decimal unitCost = 0m)
    {
        await using PenguinPlankDbContext context = _createContext();
        context.InventoryBalances.Add(new InventoryBalance
        {
            Id = Guid.NewGuid(),
            VariantId = variantId,
            LocationId = locationId,
            Quantity = quantity,
            UnitCost = unitCost,
        });
        await context.SaveChangesAsync();
    }

    /// <summary>Inserts a movement header with one line directly, bypassing the stock command service.</summary>
    public async Task<(Guid MovementId, Guid LineId)> InsertMovementAsync(Guid variantId, Guid destinationLocationId, int quantity = 1)
    {
        await using PenguinPlankDbContext context = _createContext();
        var movement = new InventoryMovement
        {
            Id = Guid.NewGuid(),
            MovementType = "Receipt",
            MovementDate = DateTimeOffset.UnixEpoch,
            DestinationLocationId = destinationLocationId,
        };
        var line = new InventoryMovementLine
        {
            Id = Guid.NewGuid(),
            InventoryMovementId = movement.Id,
            VariantId = variantId,
            Quantity = quantity,
        };
        context.InventoryMovements.Add(movement);
        context.InventoryMovementLines.Add(line);
        await context.SaveChangesAsync();
        return (movement.Id, line.Id);
    }

    public async Task<int> ReadQuantityAsync(Guid variantId, Guid locationId)
    {
        await using PenguinPlankDbContext verify = _createContext();
        return await verify.InventoryBalances.AsNoTracking()
            .Where(b => b.VariantId == variantId && b.LocationId == locationId)
            .Select(b => b.Quantity)
            .SingleOrDefaultAsync();
    }

    public async Task<int> CountMovementsAsync(Guid locationId)
    {
        await using PenguinPlankDbContext verify = _createContext();
        return await verify.InventoryMovements.CountAsync(m => m.SourceLocationId == locationId || m.DestinationLocationId == locationId);
    }

    public async Task<int> CountMovementLinesAsync(Guid variantId)
    {
        await using PenguinPlankDbContext verify = _createContext();
        return await verify.InventoryMovementLines.CountAsync(line => line.VariantId == variantId);
    }
}
