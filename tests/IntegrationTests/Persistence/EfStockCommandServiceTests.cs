using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Inventory;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="EfStockCommandService"/> against real SQL Server and the actual
/// migrations. The class uses its own database (not the shared collection) because it leaves stock
/// rows behind, which the shared reference-data tests assert are absent.
/// </summary>
public sealed class EfStockCommandServiceTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);

    private readonly SqlServerDatabaseFixture _fixture;

    public EfStockCommandServiceTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ReceiveAsync_QuantityVariant_CreatesBalanceMovementAndLineAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);

        Result<Guid> result = await ReceiveAsync(location, Line(variant, 5));

        Assert.True(result.IsSuccess);
        Assert.Equal(5, await ReadQuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        InventoryMovement movement = await verify.InventoryMovements.AsNoTracking().SingleAsync(m => m.Id == result.Value);
        Assert.Equal("Receipt", movement.MovementType);
        Assert.Equal(location, movement.DestinationLocationId);
        Assert.Null(movement.SourceLocationId);
        Assert.Equal(s_staff.UserId, movement.ActorId);
        InventoryMovementLine stored = await verify.InventoryMovementLines.AsNoTracking()
            .SingleAsync(line => line.InventoryMovementId == movement.Id);
        Assert.Equal(5, stored.Quantity);
        Assert.Equal(variant, stored.VariantId);
    }

    [Fact]
    public async Task ReceiveAsync_ExistingBalance_AddsToSingleBalanceRowAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);

        await ReceiveAsync(location, Line(variant, 2));
        await ReceiveAsync(location, Line(variant, 3));

        Assert.Equal(5, await ReadQuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.InventoryBalances.CountAsync(b => b.VariantId == variant && b.LocationId == location));
    }

    [Fact]
    public async Task TransferAsync_SufficientStock_MovesQuantityAndCarriesUnitCostAsync()
    {
        Guid source = await InsertLocationAsync();
        Guid destination = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(variant, source, 10, unitCost: 12.34m);

        Result<Guid> result = await TransferAsync(source, destination, Line(variant, 4));

        Assert.True(result.IsSuccess);
        Assert.Equal(6, await ReadQuantityAsync(variant, source));
        Assert.Equal(4, await ReadQuantityAsync(variant, destination));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        InventoryBalance destinationBalance = await verify.InventoryBalances.AsNoTracking()
            .SingleAsync(b => b.VariantId == variant && b.LocationId == destination);
        Assert.Equal(12.34m, destinationBalance.UnitCost);
        InventoryMovementLine line = await verify.InventoryMovementLines.AsNoTracking()
            .SingleAsync(l => l.InventoryMovementId == result.Value);
        Assert.Equal(0m, line.CarriedCost);
    }

    [Fact]
    public async Task TransferAsync_InsufficientStock_RejectsAndWritesNothingAsync()
    {
        Guid source = await InsertLocationAsync();
        Guid destination = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(variant, source, 3);

        Result<Guid> result = await TransferAsync(source, destination, Line(variant, 4));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code);
        Assert.Equal(3, await ReadQuantityAsync(variant, source));
        Assert.Equal(0, await ReadQuantityAsync(variant, destination));
        Assert.Equal(0, await CountMovementsAsync(source));
    }

    [Fact]
    public async Task TransferAsync_SecondLineInsufficient_RollsBackFirstLineAsync()
    {
        Guid source = await InsertLocationAsync();
        Guid destination = await InsertLocationAsync();
        Guid first = await InsertVariantAsync(TrackingMode.Quantity);
        Guid second = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(first, source, 10);
        await InsertBalanceAsync(second, source, 1);

        Result<Guid> result = await TransferAsync(source, destination, Line(first, 5), Line(second, 2));

        Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code);
        Assert.Equal(10, await ReadQuantityAsync(first, source));
        Assert.Equal(1, await ReadQuantityAsync(second, source));
        Assert.Equal(0, await ReadQuantityAsync(first, destination));
        Assert.Equal(0, await CountMovementsAsync(source));
    }

    [Fact]
    public async Task TransferAsync_ConcurrentCommandsForLastUnit_AllowsExactlyOneAsync()
    {
        Guid source = await InsertLocationAsync();
        Guid destination = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(variant, source, 1);

        Result<Guid>[] results = await Task.WhenAll(
            TransferAsync(source, destination, Line(variant, 1)),
            TransferAsync(source, destination, Line(variant, 1)));

        Assert.Equal(1, results.Count(r => r.IsSuccess));
        Assert.Equal(0, await ReadQuantityAsync(variant, source));
        Assert.Equal(1, await ReadQuantityAsync(variant, destination));
    }

    [Fact]
    public async Task ReceiveAsync_ArchivedVariant_RejectsAndWritesNothingAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity, active: false);

        Result<Guid> result = await ReceiveAsync(location, Line(variant, 1));

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Equal(0, await ReadQuantityAsync(variant, location));
        Assert.Equal(0, await CountMovementsAsync(location));
    }

    [Fact]
    public async Task ReceiveAsync_UnknownLocation_ReturnsNotFoundAsync()
    {
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);

        Result<Guid> result = await ReceiveAsync(Guid.NewGuid(), Line(variant, 1));

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task ReceiveAsync_SerializedPiece_SetsCurrentLocationAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Serialized);
        Guid piece = await InsertPieceAsync(variant);

        Result<Guid> result = await ReceiveAsync(location, new StockLineRequest { VariantId = variant, PieceId = piece, Quantity = 1 });

        Assert.True(result.IsSuccess);
        Assert.Equal(location, await ReadPieceLocationAsync(piece));
        Assert.Equal(1, await ReadQuantityAsync(variant, location));
    }

    [Fact]
    public async Task TransferAsync_PieceNotAtSource_RejectsAndLeavesPieceAsync()
    {
        Guid holding = await InsertLocationAsync();
        Guid otherSource = await InsertLocationAsync();
        Guid destination = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Serialized);
        Guid piece = await InsertPieceAsync(variant, holding);
        await InsertBalanceAsync(variant, holding, 1);
        await InsertBalanceAsync(variant, otherSource, 1);

        Result<Guid> result = await TransferAsync(
            otherSource,
            destination,
            new StockLineRequest { VariantId = variant, PieceId = piece, Quantity = 1 });

        Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
        Assert.Equal(holding, await ReadPieceLocationAsync(piece));
        Assert.Equal(1, await ReadQuantityAsync(variant, otherSource));
    }

    [Fact]
    public async Task TransferAsync_PieceAtSource_MovesPieceAndBalanceTogetherAsync()
    {
        Guid source = await InsertLocationAsync();
        Guid destination = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Serialized);
        Guid piece = await InsertPieceAsync(variant, source);
        await InsertBalanceAsync(variant, source, 1);

        Result<Guid> result = await TransferAsync(
            source,
            destination,
            new StockLineRequest { VariantId = variant, PieceId = piece, Quantity = 1 });

        Assert.True(result.IsSuccess);
        Assert.Equal(destination, await ReadPieceLocationAsync(piece));
        Assert.Equal(0, await ReadQuantityAsync(variant, source));
        Assert.Equal(1, await ReadQuantityAsync(variant, destination));
    }

    [Fact]
    public async Task RecordDamageOrDonationAsync_Piece_DecreasesBalanceAndClearsLocationAsync()
    {
        Guid source = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Serialized);
        Guid piece = await InsertPieceAsync(variant, source);
        await InsertBalanceAsync(variant, source, 1);

        Result<Guid> result = await CreateService(_fixture.CreateContext()).RecordDamageOrDonationAsync(
            new DamageOrDonationRequest
            {
                MovementType = MovementType.Damage,
                SourceLocationId = source,
                Lines = [new StockLineRequest { VariantId = variant, PieceId = piece, Quantity = 1 }],
            },
            s_staff,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Null(await ReadPieceLocationAsync(piece));
        Assert.Equal(0, await ReadQuantityAsync(variant, source));
    }

    [Fact]
    public async Task AdjustAsync_NegativeBeyondBalance_RejectsAsInsufficientStockAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(variant, location, 2);

        Result<Guid> result = await CreateService(_fixture.CreateContext()).AdjustAsync(
            new AdjustStockRequest { LocationId = location, VariantId = variant, SignedQuantity = -3, Reason = "Recount" },
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code);
        Assert.Equal(2, await ReadQuantityAsync(variant, location));
    }

    [Fact]
    public async Task AdjustAsync_PositiveAndNegative_RecordsCorrectionMovementsAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);

        Result<Guid> increase = await CreateService(_fixture.CreateContext()).AdjustAsync(
            new AdjustStockRequest { LocationId = location, VariantId = variant, SignedQuantity = 4, Reason = "Found stock" },
            s_owner,
            CancellationToken.None);
        Result<Guid> decrease = await CreateService(_fixture.CreateContext()).AdjustAsync(
            new AdjustStockRequest { LocationId = location, VariantId = variant, SignedQuantity = -1, Reason = "Lost" },
            s_owner,
            CancellationToken.None);

        Assert.True(increase.IsSuccess);
        Assert.True(decrease.IsSuccess);
        Assert.Equal(3, await ReadQuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        InventoryMovement movement = await verify.InventoryMovements.AsNoTracking().SingleAsync(m => m.Id == decrease.Value);
        Assert.Equal("Correction", movement.MovementType);
        Assert.Equal("Lost", movement.Reason);
    }

    private static StockLineRequest Line(Guid variantId, int quantity) =>
        new() { VariantId = variantId, Quantity = quantity };

    private static EfStockCommandService CreateService(PenguinPlankDbContext context) =>
        new(context, new EfTransactionRunner(context), new GuidIdentifierGenerator(), TimeProvider.System);

    private async Task<Result<Guid>> ReceiveAsync(Guid locationId, params StockLineRequest[] lines)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await CreateService(context).ReceiveAsync(
            new ReceiveStockRequest { LocationId = locationId, Lines = lines },
            s_staff,
            CancellationToken.None);
    }

    private async Task<Result<Guid>> TransferAsync(Guid sourceId, Guid destinationId, params StockLineRequest[] lines)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await CreateService(context).TransferAsync(
            new TransferStockRequest { SourceLocationId = sourceId, DestinationLocationId = destinationId, Lines = lines },
            s_staff,
            CancellationToken.None);
    }

    private async Task<int> ReadQuantityAsync(Guid variantId, Guid locationId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.InventoryBalances.AsNoTracking()
            .Where(b => b.VariantId == variantId && b.LocationId == locationId)
            .Select(b => b.Quantity)
            .SingleOrDefaultAsync();
    }

    private async Task<int> CountMovementsAsync(Guid locationId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.InventoryMovements.CountAsync(m => m.SourceLocationId == locationId || m.DestinationLocationId == locationId);
    }

    private async Task<Guid?> ReadPieceLocationAsync(Guid pieceId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.ProductPieces.AsNoTracking()
            .Where(p => p.Id == pieceId)
            .Select(p => p.CurrentLocationId)
            .SingleAsync();
    }

    private async Task<Guid> InsertLocationAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var location = new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = $"LOC-{Guid.NewGuid():N}",
            Name = "Test location",
            Type = LocationType.Workshop,
        };
        context.Locations.Add(location);
        await context.SaveChangesAsync();
        return location.Id;
    }

    private async Task<Guid> InsertVariantAsync(TrackingMode mode, bool active = true)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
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

    private async Task<Guid> InsertPieceAsync(Guid variantId, Guid? currentLocationId = null)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var piece = new ProductPiece
        {
            Id = Guid.NewGuid(),
            VariantId = variantId,
            PieceCode = $"P-{Guid.NewGuid():N}",
            CurrentLocationId = currentLocationId,
        };
        context.ProductPieces.Add(piece);
        await context.SaveChangesAsync();
        return piece.Id;
    }

    private async Task InsertBalanceAsync(Guid variantId, Guid locationId, int quantity, decimal unitCost = 0m)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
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
}
