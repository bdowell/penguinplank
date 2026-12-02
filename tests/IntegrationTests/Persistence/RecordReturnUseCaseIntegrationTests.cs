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
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
using PenguinPlank.Infrastructure.Sales;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="RecordReturnUseCase"/> over the real <see cref="EfSaleReturnStore"/>,
/// <see cref="EfStockCommandService"/>, <see cref="EfIdempotencyStore"/> and audit interceptor on SQL Server: the
/// cumulative return limit, each disposition's effect on balances, a Restocked serialized piece being sold again, retry
/// replay, concurrent returns, and rollback (requirements 10.1 to 10.7, 10.13). The class uses its own database because
/// it leaves stock and sale rows behind, which the shared reference-data tests assert are absent.
/// </summary>
public sealed class RecordReturnUseCaseIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_saleDate = new(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7));
    private static readonly Guid s_quarantine = PhaseBReferenceData.QuarantineLocationId;

    private readonly SqlServerDatabaseFixture _fixture;

    public RecordReturnUseCaseIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task RecordAsync_Restock_RaisesTheSelectedBalanceAndWritesReturnMovementAndAuditAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 4);

        Result<Guid> result = await ReturnAsync(NewKey(), Request(saleId, lineId, 3, "Restock", location, refund: 25.005m));

        Assert.True(result.IsSuccess);
        Assert.Equal(9, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        SaleReturn saleReturn = await verify.SaleReturns.SingleAsync(candidate => candidate.Id == result.Value);
        Assert.Equal(saleId, saleReturn.SaleId);
        Assert.Equal(25.01m, saleReturn.RefundTotal);
        SaleReturnLine line = await verify.SaleReturnLines.SingleAsync(candidate => candidate.SaleReturnId == saleReturn.Id);
        Assert.Equal((lineId, 3, "Restock"), (line.OriginalSaleLineId, line.Quantity, line.RestockDisposition));
        InventoryMovement movement = await verify.InventoryMovements.SingleAsync(candidate => candidate.Id == saleReturn.CompensatingMovementId);
        Assert.Equal("Return", movement.MovementType);
        Assert.Equal(saleId, movement.RelatedSaleId);
        Assert.Equal(location, movement.DestinationLocationId);
        Assert.Equal(s_staff.UserId, movement.ActorId);
        AuditEntry audit = await verify.AuditEntries.SingleAsync(entry => entry.EntityId == saleReturn.Id);
        Assert.Equal(nameof(SaleReturn), audit.EntityType);
        Assert.Equal(s_staff.UserId, audit.ActorId);
    }

    [Fact]
    public async Task RecordAsync_RestockAtAnEventLocation_RaisesTheEventBalanceNotTheWorkshopAsync()
    {
        (Guid workshop, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, Guid lineId) = await SellAsync(workshop, variant, 2);
        Guid eventLocation = await InsertLocationAsync(LocationType.Event);

        Result<Guid> result = await ReturnAsync(NewKey(), Request(saleId, lineId, 2, "Restock", eventLocation));

        Assert.True(result.IsSuccess);
        Assert.Equal(8, await QuantityAsync(variant, workshop));
        Assert.Equal(2, await QuantityAsync(variant, eventLocation));
    }

    [Fact]
    public async Task RecordAsync_RestockToTheQuarantineLocation_IsRefusedAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(5);
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 1);

        Result<Guid> result = await ReturnAsync(NewKey(), Request(saleId, lineId, 1, "Restock", s_quarantine));

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, await QuantityAsync(variant, s_quarantine));
    }

    [Fact]
    public async Task RecordAsync_Quarantine_RaisesOnlyTheQuarantineBalanceAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 3);

        Result<Guid> result = await ReturnAsync(NewKey(), Request(saleId, lineId, 2, "Quarantine", null));

        Assert.True(result.IsSuccess);
        Assert.Equal(7, await QuantityAsync(variant, location));
        Assert.Equal(2, await QuantityAsync(variant, s_quarantine));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        SaleReturn saleReturn = await verify.SaleReturns.SingleAsync(candidate => candidate.Id == result.Value);
        InventoryMovement movement = await verify.InventoryMovements.SingleAsync(candidate => candidate.Id == saleReturn.CompensatingMovementId);
        Assert.Equal(s_quarantine, movement.DestinationLocationId);
    }

    [Fact]
    public async Task RecordAsync_Scrap_RecordsQuantityAndReasonWithoutRaisingAnyBalanceAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 3);

        Result<Guid> result = await ReturnAsync(NewKey(), Request(saleId, lineId, 2, "Scrap", null, reason: "Split along the grain"));

        Assert.True(result.IsSuccess);
        Assert.Equal(7, await QuantityAsync(variant, location));
        Assert.Equal(0, await QuantityAsync(variant, s_quarantine));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        SaleReturn saleReturn = await verify.SaleReturns.SingleAsync(candidate => candidate.Id == result.Value);
        Assert.Null(saleReturn.CompensatingMovementId);
        SaleReturnLine line = await verify.SaleReturnLines.SingleAsync(candidate => candidate.SaleReturnId == saleReturn.Id);
        Assert.Equal((2, "Scrap", "Split along the grain"), (line.Quantity, line.RestockDisposition, line.Reason));
        Assert.False(await verify.InventoryMovements.AnyAsync(movement => movement.MovementType == "Return" && movement.RelatedSaleId == saleId));
        Assert.True(await verify.AuditEntries.AnyAsync(entry => entry.EntityId == saleReturn.Id));
    }

    [Fact]
    public async Task RecordAsync_CumulativeReturnsAboveTheSoldQuantity_AreRefusedAndChangeNothingAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 3);

        Result<Guid> first = await ReturnAsync(NewKey(), Request(saleId, lineId, 2, "Restock", location));
        Result<Guid> tooMany = await ReturnAsync(NewKey(), Request(saleId, lineId, 2, "Restock", location));
        Result<Guid> remaining = await ReturnAsync(NewKey(), Request(saleId, lineId, 1, "Scrap", null, reason: "chipped"));

        Assert.True(first.IsSuccess);
        Assert.Equal(ErrorCode.ReturnExceedsSoldQuantity, tooMany.Error.Code);
        Assert.True(remaining.IsSuccess);
        Assert.Equal(9, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(2, await verify.SaleReturnLines.CountAsync(line => line.OriginalSaleLineId == lineId));
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.MovementType == "Return" && movement.RelatedSaleId == saleId));
    }

    [Fact]
    public async Task RecordAsync_ConcurrentReturnsOfTheLastSoldUnit_AcceptExactlyOneAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(5);
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 1);

        Result<Guid>[] results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => ReturnAsync(NewKey(), Request(saleId, lineId, 1, "Restock", location))));

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal(ErrorCode.ReturnExceedsSoldQuantity, result.Error.Code));
        Assert.Equal(5, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.SaleReturnLines.CountAsync(line => line.OriginalSaleLineId == lineId));
    }

    [Fact]
    public async Task RecordAsync_RestockedSerializedPiece_EndsItsSoldDispositionAndCanBeSoldAgainAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 1, piece);

        Result<Guid> returned = await ReturnAsync(NewKey(), Request(saleId, lineId, 1, "Restock", location));

        Assert.True(returned.IsSuccess);
        await using (PenguinPlankDbContext verify = _fixture.CreateContext())
        {
            ProductPiece stored = await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece);
            Assert.Equal(SaleDisposition.Returned, stored.SaleDisposition);
            Assert.Equal(location, stored.CurrentLocationId);
        }

        Assert.Equal(1, await QuantityAsync(variant, location));
        (Guid resaleId, _) = await SellAsync(location, variant, 1, piece);
        Assert.NotEqual(saleId, resaleId);
        Assert.Equal(0, await QuantityAsync(variant, location));
        Result<Guid> again = await ReturnAsync(NewKey(), Request(saleId, lineId, 1, "Restock", location));
        Assert.Equal(ErrorCode.ReturnExceedsSoldQuantity, again.Error.Code);
    }

    [Fact]
    public async Task RecordAsync_QuarantinedSerializedPiece_MovesToQuarantineAndStaysSoldAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 1, piece);

        Result<Guid> returned = await ReturnAsync(NewKey(), Request(saleId, lineId, 1, "Quarantine", null));

        Assert.True(returned.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece);
        Assert.Equal(SaleDisposition.Sold, stored.SaleDisposition);
        Assert.Equal(s_quarantine, stored.CurrentLocationId);
        Assert.Equal(1, await QuantityAsync(variant, s_quarantine));
        Result<Guid> resale = await TrySellAsync(location, variant, 1, piece);
        Assert.Equal(ErrorCode.SerializedPieceUnavailable, resale.Error.Code);
    }

    [Fact]
    public async Task RecordAsync_RestockToAnArchivedLocation_RollsBackThePieceDispositionAndTheReturnAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 1, piece);
        Guid archived = await InsertLocationAsync(LocationType.Workshop, active: false);

        Result<Guid> result = await ReturnAsync(NewKey(), Request(saleId, lineId, 1, "Restock", archived));

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece);
        Assert.Equal(SaleDisposition.Sold, stored.SaleDisposition);
        Assert.Null(stored.CurrentLocationId);
        Assert.False(await verify.SaleReturnLines.AnyAsync(line => line.OriginalSaleLineId == lineId));
        Assert.False(await verify.InventoryMovements.AnyAsync(movement => movement.MovementType == "Return" && movement.RelatedSaleId == saleId));
        Assert.Equal(0, await QuantityAsync(variant, archived));
    }

    [Fact]
    public async Task RecordAsync_ReturnRowFailsAfterTheMovement_RollsBackBalanceMovementAndPieceAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 1, piece);
        string constraint = $"CK_Test_FailReturnLine_{Guid.NewGuid():N}";

        // A constraint that only this sale line's return violates makes the return insert fail after the movement.
        await using (PenguinPlankDbContext setup = _fixture.CreateContext())
        {
            // DDL cannot take parameters. Both values are generated by this test, never supplied by a caller.
            string addConstraint =
                $"ALTER TABLE [SaleReturnLines] WITH NOCHECK ADD CONSTRAINT [{constraint}] CHECK ([OriginalSaleLineId] <> '{lineId}')";
            await setup.Database.ExecuteSqlRawAsync(addConstraint);
        }

        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(
                () => ReturnAsync(NewKey(), Request(saleId, lineId, 1, "Restock", location)));
        }
        finally
        {
            await using PenguinPlankDbContext cleanup = _fixture.CreateContext();
            string dropConstraint = $"ALTER TABLE [SaleReturnLines] DROP CONSTRAINT [{constraint}]";
            await cleanup.Database.ExecuteSqlRawAsync(dropConstraint);
        }

        Assert.Equal(0, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece);
        Assert.Equal(SaleDisposition.Sold, stored.SaleDisposition);
        Assert.Null(stored.CurrentLocationId);
        Assert.False(await verify.InventoryMovements.AnyAsync(movement => movement.MovementType == "Return" && movement.RelatedSaleId == saleId));
        Assert.False(await verify.SaleReturns.AnyAsync(candidate => candidate.SaleId == saleId));
    }

    [Fact]
    public async Task RecordAsync_RetryWithTheSameKey_ReturnsTheSameReturnAndWritesOnceAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 4);
        string key = NewKey();
        RecordReturnRequest request = Request(saleId, lineId, 2, "Restock", location);

        Result<Guid> first = await ReturnAsync(key, request);
        Result<Guid> retry = await ReturnAsync(key, request);
        Result<Guid> changed = await ReturnAsync(key, Request(saleId, lineId, 3, "Restock", location));

        Assert.Equal(first.Value, retry.Value);
        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        Assert.Equal(8, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.SaleReturnLines.CountAsync(line => line.OriginalSaleLineId == lineId));
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.MovementType == "Return" && movement.RelatedSaleId == saleId));
    }

    [Fact]
    public async Task RecordAsync_LineOfAnotherSale_ReturnsNotFoundAndChangesNothingAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, _) = await SellAsync(location, variant, 1);
        (_, Guid otherLineId) = await SellAsync(location, variant, 1);

        Result<Guid> result = await ReturnAsync(NewKey(), Request(saleId, otherLineId, 1, "Restock", location));

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Equal(8, await QuantityAsync(variant, location));
    }

    private static string NewKey() => $"key-{Guid.NewGuid():N}";

    private static RecordReturnRequest Request(
        Guid saleId,
        Guid saleLineId,
        int quantity,
        string disposition,
        Guid? locationId,
        decimal refund = 10m,
        string? reason = null) =>
        new()
        {
            SaleId = saleId,
            SaleLineId = saleLineId,
            Quantity = quantity,
            RefundAmount = refund,
            Disposition = disposition,
            LocationId = locationId,
            Reason = reason,
        };

    private PenguinPlankDbContext NewContext()
    {
        DbContextOptions<PenguinPlankDbContext> options =
            new DbContextOptionsBuilder<PenguinPlankDbContext>()
                .UseSqlServer(_fixture.ConnectionString)
                .AddInterceptors(new AuditSaveChangesInterceptor(new FixedActorAccessor(s_staff), TimeProvider.System))
                .Options;
        return new PenguinPlankDbContext(options);
    }

    private async Task<Result<Guid>> ReturnAsync(string key, RecordReturnRequest request)
    {
        await using PenguinPlankDbContext context = NewContext();
        var runner = new EfTransactionRunner(context);
        var identifiers = new GuidIdentifierGenerator();
        var stock = new EfStockCommandService(context, runner, identifiers, TimeProvider.System);
        var useCase = new RecordReturnUseCase(
            new EfSaleReturnStore(context, identifiers, TimeProvider.System),
            stock,
            runner,
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)),
            TimeProvider.System,
            TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId));
        return await useCase.RecordAsync(request, key, s_staff, CancellationToken.None);
    }

    private async Task<Result<Guid>> TrySellAsync(Guid locationId, Guid variantId, int quantity, Guid? pieceId)
    {
        await using PenguinPlankDbContext context = NewContext();
        var runner = new EfTransactionRunner(context);
        var identifiers = new GuidIdentifierGenerator();
        var stock = new EfStockCommandService(context, runner, identifiers, TimeProvider.System);
        var useCase = new RecordSaleUseCase(
            new EfSaleStore(context, stock, identifiers, TimeProvider.System),
            runner,
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)));
        return await useCase.RecordAsync(
            new RecordSaleRequest
            {
                SaleDate = s_saleDate,
                Channel = "Market",
                LocationId = locationId,
                Lines =
                [
                    new SaleLineRequest
                    {
                        VariantId = variantId,
                        PieceId = pieceId,
                        Quantity = quantity,
                        UnitPrice = 10m,
                        LineDiscount = 0m,
                        Tax = 0m,
                    },
                ],
            },
            NewKey(),
            s_staff,
            CancellationToken.None);
    }

    private async Task<(Guid SaleId, Guid SaleLineId)> SellAsync(Guid locationId, Guid variantId, int quantity, Guid? pieceId = null)
    {
        Result<Guid> sale = await TrySellAsync(locationId, variantId, quantity, pieceId);
        Assert.True(sale.IsSuccess, sale.IsFailure ? sale.Error.Message : null);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Guid lineId = await verify.SaleLines.Where(line => line.SaleId == sale.Value).Select(line => line.Id).SingleAsync();
        return (sale.Value, lineId);
    }

    private async Task<int> QuantityAsync(Guid variantId, Guid locationId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.InventoryBalances.AsNoTracking()
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();
    }

    private async Task<(Guid LocationId, Guid VariantId)> SeedQuantityVariantAsync(int quantity)
    {
        Guid location = await InsertLocationAsync(LocationType.Workshop);
        Guid variant = await InsertVariantAsync(TrackingMode.Quantity);
        await InsertBalanceAsync(variant, location, quantity);
        return (location, variant);
    }

    private async Task<(Guid LocationId, Guid VariantId, Guid PieceId)> SeedSerializedPieceAsync()
    {
        Guid location = await InsertLocationAsync(LocationType.Workshop);
        Guid variant = await InsertVariantAsync(TrackingMode.Serialized);
        Guid piece = await InsertPieceAsync(variant, location);
        await InsertBalanceAsync(variant, location, 1);
        return (location, variant, piece);
    }

    private async Task<Guid> InsertLocationAsync(LocationType type, bool active = true)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        Guid? eventId = null;
        if (type == LocationType.Event)
        {
            var marketEvent = new Event
            {
                Id = Guid.NewGuid(),
                Name = $"Market {Guid.NewGuid():N}",
                Timezone = "America/Los_Angeles",
                StartDate = s_saleDate,
                EndDate = s_saleDate,
                Status = EventStatusNames.ToStored(EventStatus.InProgress),
            };
            context.Events.Add(marketEvent);
            eventId = marketEvent.Id;
        }

        var location = new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = $"LOC-{Guid.NewGuid():N}",
            Name = "Test location",
            Type = type,
            EventId = eventId,
            ActiveFlag = active,
        };
        context.Locations.Add(location);
        await context.SaveChangesAsync();
        return location.Id;
    }

    private async Task<Guid> InsertVariantAsync(TrackingMode mode)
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
            ActiveFlag = true,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();
        return variant.Id;
    }

    private async Task<Guid> InsertPieceAsync(Guid variantId, Guid currentLocationId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var piece = new ProductPiece
        {
            Id = Guid.NewGuid(),
            VariantId = variantId,
            PieceCode = $"P-{Guid.NewGuid():N}",
            CurrentLocationId = currentLocationId,
            ActiveFlag = true,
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
