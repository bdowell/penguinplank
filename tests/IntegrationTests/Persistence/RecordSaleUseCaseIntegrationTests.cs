using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Auditing;
using PenguinPlank.Infrastructure.Idempotency;
using PenguinPlank.Infrastructure.Inventory;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Sales;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="RecordSaleUseCase"/> over the real <see cref="EfSaleStore"/>,
/// <see cref="EfStockCommandService"/>, <see cref="EfIdempotencyStore"/> and audit interceptor on SQL Server: one
/// transaction for the sale, its lines and the Sale movement, all-or-nothing multi-line sales, retry replay, one Sold
/// disposition per serialized piece, and closed Events (requirements 9.3 to 9.9, 9.11 to 9.13, 9.15, 12.10). The class
/// uses its own database because it leaves stock and sale rows behind, which the shared reference-data tests assert
/// are absent.
/// </summary>
public sealed class RecordSaleUseCaseIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_saleDate = new(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7));

    private readonly SqlServerDatabaseFixture _fixture;

    public RecordSaleUseCaseIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task RecordAsync_QuantityVariant_WritesSaleLineMovementAndAuditInOneTransactionAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(variant, location, 10);

        Result<Guid> result = await RecordAsync(NewKey(), Request(location, Line(variant, 3, unitPrice: 10.005m, tax: 0.825m)));

        Assert.True(result.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Sale sale = await verify.Sales.SingleAsync(candidate => candidate.Id == result.Value);
        Assert.Equal(30.03m, sale.Subtotal);
        Assert.Equal(0.83m, sale.TaxTotal);
        Assert.Equal(30.86m, sale.GrandTotal);
        Assert.Null(sale.CostSnapshot);
        Assert.Equal(PaymentMethod.Card, sale.PaymentMethod);
        SaleLine line = await verify.SaleLines.SingleAsync(candidate => candidate.SaleId == sale.Id);
        Assert.Equal(10.01m, line.UnitPrice);
        Assert.Equal(3, line.Quantity);
        Assert.Null(line.CostSnapshot);
        InventoryMovement movement = await verify.InventoryMovements.SingleAsync(candidate => candidate.RelatedSaleId == sale.Id);
        Assert.Equal(movement.Id, sale.MovementId);
        Assert.Equal("Sale", movement.MovementType);
        Assert.Equal(location, movement.SourceLocationId);
        Assert.Equal(s_staff.UserId, movement.ActorId);
        Assert.Equal(7, await QuantityAsync(variant, location));
        AuditEntry audit = await verify.AuditEntries.SingleAsync(entry => entry.EntityId == sale.Id);
        Assert.Equal(nameof(Sale), audit.EntityType);
        Assert.Equal(s_staff.UserId, audit.ActorId);
    }

    [Fact]
    public async Task RecordAsync_SecondLineInsufficient_RollsBackTheWholeSaleIncludingAPieceAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid enough = await InsertVariantAsync(TrackingMode.Quantity);
        Guid scarce = await InsertVariantAsync(TrackingMode.Quantity);
        Guid serialized = await InsertVariantAsync(TrackingMode.Serialized);
        Guid piece = await InsertPieceAsync(serialized, location);
        await InsertBalanceAsync(enough, location, 10);
        await InsertBalanceAsync(scarce, location, 1);
        await InsertBalanceAsync(serialized, location, 1);

        Result<Guid> result = await RecordAsync(
            NewKey(),
            Request(location, Line(enough, 4), Line(serialized, 1, pieceId: piece), Line(scarce, 2)));

        Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code);
        Assert.Equal(10, await QuantityAsync(enough, location));
        Assert.Equal(1, await QuantityAsync(scarce, location));
        Assert.Equal(1, await QuantityAsync(serialized, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.SaleLines.AnyAsync(line => line.VariantId == enough || line.VariantId == scarce || line.VariantId == serialized));
        Assert.False(await verify.InventoryMovements.AnyAsync(movement => movement.SourceLocationId == location));
        ProductPiece stored = await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece);
        Assert.Equal(SaleDisposition.None, stored.SaleDisposition);
        Assert.Equal(location, stored.CurrentLocationId);
    }

    [Fact]
    public async Task RecordAsync_RetryWithTheSameKey_ReturnsTheSameSaleAndWritesOnceAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(variant, location, 5);
        string key = NewKey();
        RecordSaleRequest request = Request(location, Line(variant, 2));

        Result<Guid> first = await RecordAsync(key, request);
        Result<Guid> retry = await RecordAsync(key, request);
        Result<Guid> changed = await RecordAsync(key, Request(location, Line(variant, 3)));

        Assert.Equal(first.Value, retry.Value);
        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        Assert.Equal(3, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.SourceLocationId == location));
        Assert.Equal(1, await verify.SaleLines.CountAsync(line => line.VariantId == variant));
    }

    [Fact]
    public async Task RecordAsync_SerializedPieceSoldTwice_RejectsTheSecondSaleAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();

        Result<Guid> first = await RecordAsync(NewKey(), Request(location, Line(variant, 1, pieceId: piece)));
        Result<Guid> second = await RecordAsync(NewKey(), Request(location, Line(variant, 1, pieceId: piece)));

        Assert.True(first.IsSuccess);
        Assert.Equal(ErrorCode.SerializedPieceUnavailable, second.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece);
        Assert.Equal(SaleDisposition.Sold, stored.SaleDisposition);
        Assert.Null(stored.CurrentLocationId);
        Assert.Equal(1, await verify.SaleLines.CountAsync(line => line.PieceId == piece));
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.SourceLocationId == location));
    }

    [Fact]
    public async Task RecordAsync_SameSerializedPieceOnTwoLinesOfOneSale_RejectsTheWholeSaleAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();

        Result<Guid> result = await RecordAsync(
            NewKey(),
            Request(location, Line(variant, 1, pieceId: piece), Line(variant, 1, pieceId: piece)));

        Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(SaleDisposition.None, (await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece)).SaleDisposition);
        Assert.False(await verify.SaleLines.AnyAsync(line => line.PieceId == piece));
    }

    [Fact]
    public async Task RecordAsync_ConcurrentSalesOfTheSamePiece_AcceptExactlyOneAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();

        Result<Guid>[] results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => RecordAsync(NewKey(), Request(location, Line(variant, 1, pieceId: piece)))));

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.All(
            results.Where(result => result.IsFailure),
            result => Assert.Contains(
                result.Error.Code,
                new[] { ErrorCode.SerializedPieceUnavailable, ErrorCode.StaleVersion }));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.SaleLines.CountAsync(line => line.PieceId == piece));
        Assert.Equal(0, await QuantityAsync(variant, location));
    }

    [Fact]
    public async Task RecordAsync_ConcurrentSalesOfTheLastUnit_AcceptExactlyOneAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(variant, location, 1);

        Result<Guid>[] results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => RecordAsync(NewKey(), Request(location, Line(variant, 1)))));

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code));
        Assert.Equal(0, await QuantityAsync(variant, location));
    }

    [Fact]
    public async Task RecordAsync_PieceReturnedAfterASale_CanBeSoldAgainAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();
        Result<Guid> first = await RecordAsync(NewKey(), Request(location, Line(variant, 1, pieceId: piece)));
        await using (PenguinPlankDbContext restock = _fixture.CreateContext())
        {
            await restock.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE [ProductPieces] SET [SaleDisposition] = 'Returned', [CurrentLocationId] = {location} WHERE [Id] = {piece}");
            await restock.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE [InventoryBalances] SET [Quantity] = 1 WHERE [VariantId] = {variant} AND [LocationId] = {location}");
        }

        Result<Guid> resale = await RecordAsync(NewKey(), Request(location, Line(variant, 1, pieceId: piece)));

        Assert.True(first.IsSuccess);
        Assert.True(resale.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(SaleDisposition.Sold, (await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece)).SaleDisposition);
    }

    [Fact]
    public async Task RecordAsync_NamedEvent_ConsumesStockFromTheEventLocationOnlyAsync()
    {
        Guid workshop = await InsertLocationAsync();
        (Guid eventId, Guid eventLocation) = await InsertEventAsync(EventStatus.InProgress);
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(variant, workshop, 10);
        await InsertBalanceAsync(variant, eventLocation, 4);

        Result<Guid> result = await RecordAsync(NewKey(), Request(workshop, Line(variant, 3)) with { EventId = eventId });

        Assert.True(result.IsSuccess);
        Assert.Equal(10, await QuantityAsync(variant, workshop));
        Assert.Equal(1, await QuantityAsync(variant, eventLocation));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Sale sale = await verify.Sales.SingleAsync(candidate => candidate.Id == result.Value);
        Assert.Equal(eventId, sale.EventId);
        Assert.Equal(eventLocation, (await verify.InventoryMovements.SingleAsync(movement => movement.Id == sale.MovementId)).SourceLocationId);
    }

    [Fact]
    public async Task RecordAsync_ClosedEvent_RejectsNamedAndStatedLocationSalesAsync()
    {
        (Guid eventId, Guid eventLocation) = await InsertEventAsync(EventStatus.Closed);
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(variant, eventLocation, 4);

        Result<Guid> named = await RecordAsync(NewKey(), Request(eventLocation, Line(variant, 1)) with { EventId = eventId });
        Result<Guid> stated = await RecordAsync(NewKey(), Request(eventLocation, Line(variant, 1)));

        Assert.Equal(ErrorCode.EventClosed, named.Error.Code);
        Assert.Equal(ErrorCode.EventClosed, stated.Error.Code);
        Assert.Equal(4, await QuantityAsync(variant, eventLocation));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.SaleLines.AnyAsync(line => line.VariantId == variant));
    }

    [Fact]
    public async Task RecordAsync_ArchivedVariantOrPiece_RejectsTheSaleAndLeavesThePieceAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid archivedVariant = await InsertVariantAsync(TrackingMode.Quantity, active: false);
        await InsertBalanceAsync(archivedVariant, location, 3);
        (Guid pieceLocation, Guid pieceVariant, Guid archivedPiece) = await SeedSerializedPieceAsync(pieceActive: false);

        Result<Guid> variantSale = await RecordAsync(NewKey(), Request(location, Line(archivedVariant, 1)));
        Result<Guid> pieceSale = await RecordAsync(NewKey(), Request(pieceLocation, Line(pieceVariant, 1, pieceId: archivedPiece)));

        Assert.Equal(ErrorCode.ArchivedRecord, variantSale.Error.Code);
        Assert.Equal(ErrorCode.ArchivedRecord, pieceSale.Error.Code);
        Assert.Equal(3, await QuantityAsync(archivedVariant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(SaleDisposition.None, (await verify.ProductPieces.SingleAsync(candidate => candidate.Id == archivedPiece)).SaleDisposition);
        Assert.False(await verify.SaleLines.AnyAsync(line => line.VariantId == archivedVariant));
    }

    [Fact]
    public async Task RecordAsync_SaleRowFailsAfterTheMovement_RollsBackBalanceMovementAndPieceAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();
        string constraint = $"CK_Test_FailSaleLine_{Guid.NewGuid():N}";

        // A constraint that only this variant's sale line violates makes the sale insert fail after the movement.
        await using (PenguinPlankDbContext setup = _fixture.CreateContext())
        {
            // DDL cannot take parameters. Both values are generated by this test, never supplied by a caller.
            string addConstraint =
                $"ALTER TABLE [SaleLines] WITH NOCHECK ADD CONSTRAINT [{constraint}] CHECK ([VariantId] <> '{variant}')";
            await setup.Database.ExecuteSqlRawAsync(addConstraint);
        }

        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(
                () => RecordAsync(NewKey(), Request(location, Line(variant, 1, pieceId: piece))));
        }
        finally
        {
            await using PenguinPlankDbContext cleanup = _fixture.CreateContext();
            string dropConstraint = $"ALTER TABLE [SaleLines] DROP CONSTRAINT [{constraint}]";
            await cleanup.Database.ExecuteSqlRawAsync(dropConstraint);
        }

        Assert.Equal(1, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece);
        Assert.Equal(SaleDisposition.None, stored.SaleDisposition);
        Assert.Equal(location, stored.CurrentLocationId);
        Assert.False(await verify.InventoryMovements.AnyAsync(movement => movement.SourceLocationId == location));
        Assert.False(await verify.SaleLines.AnyAsync(line => line.VariantId == variant));
    }

    private static string NewKey() => $"key-{Guid.NewGuid():N}";

    private static SaleLineRequest Line(
        Guid variantId,
        int quantity,
        Guid? pieceId = null,
        decimal unitPrice = 10m,
        decimal tax = 0m) =>
        new()
        {
            VariantId = variantId,
            PieceId = pieceId,
            Quantity = quantity,
            UnitPrice = unitPrice,
            LineDiscount = 0m,
            Tax = tax,
        };

    private static RecordSaleRequest Request(Guid locationId, params SaleLineRequest[] lines) =>
        new()
        {
            SaleDate = s_saleDate,
            Channel = "Market",
            LocationId = locationId,
            PaymentMethod = "Card",
            Lines = lines,
        };

    private async Task<Result<Guid>> RecordAsync(string key, RecordSaleRequest request)
    {
        var accessor = new FixedActorAccessor(s_staff);
        DbContextOptions<PenguinPlankDbContext> options =
            new DbContextOptionsBuilder<PenguinPlankDbContext>()
                .UseSqlServer(_fixture.ConnectionString)
                .AddInterceptors(new AuditSaveChangesInterceptor(accessor, TimeProvider.System))
                .Options;
        await using var context = new PenguinPlankDbContext(options);
        var runner = new EfTransactionRunner(context);
        var identifiers = new GuidIdentifierGenerator();
        var stock = new EfStockCommandService(context, runner, identifiers, TimeProvider.System);
        var useCase = new RecordSaleUseCase(
            new EfSaleStore(context, stock, identifiers, TimeProvider.System),
            runner,
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)));
        return await useCase.RecordAsync(request, key, s_staff, CancellationToken.None);
    }

    private async Task<int> QuantityAsync(Guid variantId, Guid locationId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.InventoryBalances.AsNoTracking()
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();
    }

    private async Task<(Guid LocationId, Guid VariantId, Guid PieceId)> SeedSerializedPieceAsync(bool pieceActive = true)
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync(TrackingMode.Serialized);
        Guid piece = await InsertPieceAsync(variant, location, pieceActive);
        await InsertBalanceAsync(variant, location, 1);
        return (location, variant, piece);
    }

    private async Task<Guid> InsertLocationAsync(LocationType type = LocationType.Workshop, Guid? eventId = null)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var location = new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = $"LOC-{Guid.NewGuid():N}",
            Name = "Test location",
            Type = type,
            EventId = eventId,
        };
        context.Locations.Add(location);
        await context.SaveChangesAsync();
        return location.Id;
    }

    private async Task<(Guid EventId, Guid LocationId)> InsertEventAsync(EventStatus status)
    {
        Guid eventId;
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            var marketEvent = new Event
            {
                Id = Guid.NewGuid(),
                Name = $"Market {Guid.NewGuid():N}",
                Timezone = "America/Los_Angeles",
                StartDate = s_saleDate,
                EndDate = s_saleDate,
                Status = EventStatusNames.ToStored(status),
            };
            context.Events.Add(marketEvent);
            await context.SaveChangesAsync();
            eventId = marketEvent.Id;
        }

        return (eventId, await InsertLocationAsync(LocationType.Event, eventId));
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

    private async Task<Guid> InsertPieceAsync(Guid variantId, Guid currentLocationId, bool active = true)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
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

    private async Task InsertBalanceAsync(Guid variantId, Guid locationId, int quantity)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.InventoryBalances.Add(new InventoryBalance
        {
            Id = Guid.NewGuid(),
            VariantId = variantId,
            LocationId = locationId,
            Quantity = quantity,
        });
        await context.SaveChangesAsync();
    }

    private sealed class FixedActorAccessor : IActorContextAccessor
    {
        public FixedActorAccessor(ActorContext actor)
        {
            Current = actor;
        }

        public ActorContext? Current { get; private set; }

        public void SetCurrent(ActorContext actor)
        {
            ArgumentNullException.ThrowIfNull(actor);
            Current = actor;
        }
    }
}
