using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Auditing;
using PenguinPlank.Infrastructure.Idempotency;
using PenguinPlank.Infrastructure.Inventory;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
using PenguinPlank.Infrastructure.Sales;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="ReverseSaleUseCase"/> over the real <see cref="EfSaleReversalStore"/>,
/// <see cref="EfStockCommandService"/>, <see cref="EfIdempotencyStore"/> and audit interceptor on SQL Server: a
/// reversal after a partial return, a second reversal, a retry, serialized pieces, rollback, concurrent reversals, and
/// a return after a reversal (requirements 10.8 to 10.13). The class uses its own database because it leaves stock and
/// sale rows behind, which the shared reference-data tests assert are absent.
/// </summary>
public sealed class ReverseSaleUseCaseIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_saleDate = new(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7));
    private static readonly Guid s_quarantine = PhaseBReferenceData.QuarantineLocationId;

    private readonly SqlServerDatabaseFixture _fixture;

    public ReverseSaleUseCaseIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ReverseAsync_AfterAPartialReturn_PutsBackOnlyTheUnreturnedQuantityAndLeavesTheOriginalsUnchangedAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 4);
        Assert.True((await ReturnAsync(NewKey(), saleId, lineId, 1, "Restock", location)).IsSuccess);
        Assert.True((await ReturnAsync(NewKey(), saleId, lineId, 1, "Quarantine", null)).IsSuccess);
        SaleSnapshot before = await SnapshotAsync(saleId);

        Result<Guid> result = await ReverseAsync(NewKey(), saleId, "Entered by mistake");

        Assert.True(result.IsSuccess);
        Assert.Equal(10 - 4 + 1 + 2, await QuantityAsync(variant, location));
        Assert.Equal(1, await QuantityAsync(variant, s_quarantine));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Sale reversal = await verify.Sales.SingleAsync(candidate => candidate.Id == result.Value);
        Assert.Equal(saleId, reversal.ReversalOfSaleId);
        Assert.Equal(-20m, reversal.GrandTotal);
        Assert.False(await verify.SaleLines.AnyAsync(line => line.SaleId == reversal.Id));
        InventoryMovement movement = await verify.InventoryMovements.SingleAsync(candidate => candidate.Id == reversal.MovementId);
        Assert.Equal("Return", movement.MovementType);
        Assert.Equal(saleId, movement.RelatedSaleId);
        Assert.Equal(location, movement.DestinationLocationId);
        Assert.Equal("Entered by mistake", movement.Reason);
        Assert.Equal(s_owner.UserId, movement.ActorId);
        InventoryMovementLine movementLine = await verify.InventoryMovementLines.SingleAsync(line => line.InventoryMovementId == movement.Id);
        Assert.Equal(2, movementLine.Quantity);
        AuditEntry audit = await verify.AuditEntries.SingleAsync(entry => entry.EntityId == reversal.Id);
        Assert.Equal(nameof(Sale), audit.EntityType);
        Assert.Equal(s_owner.UserId, audit.ActorId);
        Assert.Equal(before, await SnapshotAsync(saleId));
    }

    [Fact]
    public async Task ReverseAsync_TheSecondReversal_ReturnsSaleAlreadyReversedAndAddsNothingAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, _) = await SellAsync(location, variant, 3);

        Result<Guid> first = await ReverseAsync(NewKey(), saleId, null);
        Result<Guid> second = await ReverseAsync(NewKey(), saleId, null);

        Assert.True(first.IsSuccess);
        Assert.Equal(ErrorCode.SaleAlreadyReversed, second.Error.Code);
        Assert.Equal(10, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.Sales.CountAsync(candidate => candidate.ReversalOfSaleId == saleId));
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.MovementType == "Return" && movement.RelatedSaleId == saleId));
    }

    [Fact]
    public async Task ReverseAsync_RetryWithTheSameKey_ReturnsTheSameReversalAndWritesOnceAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, _) = await SellAsync(location, variant, 3);
        string key = NewKey();

        Result<Guid> first = await ReverseAsync(key, saleId, "dup");
        Result<Guid> retry = await ReverseAsync(key, saleId, "dup");
        Result<Guid> changed = await ReverseAsync(key, saleId, "other reason");

        Assert.Equal(first.Value, retry.Value);
        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        Assert.Equal(10, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.Sales.CountAsync(candidate => candidate.ReversalOfSaleId == saleId));
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.MovementType == "Return" && movement.RelatedSaleId == saleId));
    }

    [Fact]
    public async Task ReverseAsync_Staff_IsForbiddenAndChangesNothingAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, _) = await SellAsync(location, variant, 3);

        Result<Guid> result = await ReverseAsync(NewKey(), saleId, null, s_staff);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Equal(7, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.Sales.AnyAsync(candidate => candidate.ReversalOfSaleId == saleId));
    }

    [Fact]
    public async Task ReverseAsync_FullyReturnedSale_RecordsTheReversalWithoutAMovementAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 2);
        Assert.True((await ReturnAsync(NewKey(), saleId, lineId, 2, "Restock", location, refund: 20m)).IsSuccess);

        Result<Guid> result = await ReverseAsync(NewKey(), saleId, "closed out");

        Assert.True(result.IsSuccess);
        Assert.Equal(10, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Sale reversal = await verify.Sales.SingleAsync(candidate => candidate.Id == result.Value);
        Assert.Null(reversal.MovementId);
        Assert.Equal(0m, reversal.GrandTotal);
    }

    [Fact]
    public async Task ReverseAsync_SaleFromAnotherLocation_PutsStockBackAtThatLocationOnlyAsync()
    {
        (Guid workshop, Guid variant) = await SeedQuantityVariantAsync(10);
        Guid other = await InsertLocationAsync(LocationType.Workshop);
        await InsertBalanceAsync(variant, other, 5);
        (Guid saleId, _) = await SellAsync(other, variant, 2);

        Result<Guid> result = await ReverseAsync(NewKey(), saleId, null);

        Assert.True(result.IsSuccess);
        Assert.Equal(5, await QuantityAsync(variant, other));
        Assert.Equal(10, await QuantityAsync(variant, workshop));
    }

    [Fact]
    public async Task ReverseAsync_UnreturnedSerializedPiece_EndsSoldAndCanBeSoldAgainAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();
        (Guid saleId, _) = await SellAsync(location, variant, 1, piece);

        Result<Guid> result = await ReverseAsync(NewKey(), saleId, null);

        Assert.True(result.IsSuccess);
        await using (PenguinPlankDbContext verify = _fixture.CreateContext())
        {
            ProductPiece stored = await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece);
            Assert.Equal(SaleDisposition.Returned, stored.SaleDisposition);
            Assert.Equal(location, stored.CurrentLocationId);
        }

        Assert.Equal(1, await QuantityAsync(variant, location));
        Result<Guid> resale = await TrySellAsync(location, variant, 1, piece);
        Assert.True(resale.IsSuccess);
    }

    [Fact]
    public async Task ReverseAsync_QuarantinedSerializedPiece_KeepsItsQuarantineDispositionAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 1, piece);
        Assert.True((await ReturnAsync(NewKey(), saleId, lineId, 1, "Quarantine", null)).IsSuccess);

        Result<Guid> result = await ReverseAsync(NewKey(), saleId, null);

        Assert.True(result.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece);
        Assert.Equal(SaleDisposition.Sold, stored.SaleDisposition);
        Assert.Equal(s_quarantine, stored.CurrentLocationId);
        Assert.Equal(0, await QuantityAsync(variant, location));
    }

    [Fact]
    public async Task ReverseAsync_CompensatingMovementFails_RollsBackThePieceDispositionAndTheReversalAsync()
    {
        (Guid location, Guid variant, Guid piece) = await SeedSerializedPieceAsync();
        (Guid saleId, _) = await SellAsync(location, variant, 1, piece);
        await using (PenguinPlankDbContext archive = _fixture.CreateContext())
        {
            await archive.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Locations] SET [ActiveFlag] = 0 WHERE [Id] = {location}");
        }

        Result<Guid> result = await ReverseAsync(NewKey(), saleId, null);

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.SingleAsync(candidate => candidate.Id == piece);
        Assert.Equal(SaleDisposition.Sold, stored.SaleDisposition);
        Assert.Null(stored.CurrentLocationId);
        Assert.False(await verify.Sales.AnyAsync(candidate => candidate.ReversalOfSaleId == saleId));
        Assert.False(await verify.InventoryMovements.AnyAsync(movement => movement.MovementType == "Return" && movement.RelatedSaleId == saleId));
    }

    [Fact]
    public async Task ReverseAsync_ReversalRowFailsAfterTheMovement_RollsBackBalanceAndMovementAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, _) = await SellAsync(location, variant, 3);
        string constraint = $"CK_Test_FailReversal_{Guid.NewGuid():N}";

        // A constraint that only this sale's reversal violates makes the insert fail after the movement.
        await using (PenguinPlankDbContext setup = _fixture.CreateContext())
        {
            // DDL cannot take parameters. Both values are generated by this test, never supplied by a caller.
            string addConstraint =
                $"ALTER TABLE [Sales] WITH NOCHECK ADD CONSTRAINT [{constraint}] CHECK ([ReversalOfSaleId] IS NULL OR [ReversalOfSaleId] <> '{saleId}')";
            await setup.Database.ExecuteSqlRawAsync(addConstraint);
        }

        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => ReverseAsync(NewKey(), saleId, null));
        }
        finally
        {
            await using PenguinPlankDbContext cleanup = _fixture.CreateContext();
            string dropConstraint = $"ALTER TABLE [Sales] DROP CONSTRAINT [{constraint}]";
            await cleanup.Database.ExecuteSqlRawAsync(dropConstraint);
        }

        Assert.Equal(7, await QuantityAsync(variant, location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.InventoryMovements.AnyAsync(movement => movement.MovementType == "Return" && movement.RelatedSaleId == saleId));
        Assert.False(await verify.Sales.AnyAsync(candidate => candidate.ReversalOfSaleId == saleId));
    }

    [Fact]
    public async Task ReverseAsync_ConcurrentReversalsOfOneSale_AcceptExactlyOneAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, _) = await SellAsync(location, variant, 3);

        Result<Guid>[] results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ReverseAsync(NewKey(), saleId, null)));

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal(ErrorCode.SaleAlreadyReversed, result.Error.Code));
        Assert.Equal(10, await QuantityAsync(variant, location));
    }

    [Fact]
    public async Task ReverseAsync_ReversalOfAReversal_IsRefusedAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, _) = await SellAsync(location, variant, 3);
        Result<Guid> first = await ReverseAsync(NewKey(), saleId, null);

        Result<Guid> again = await ReverseAsync(NewKey(), first.Value, null);

        Assert.Equal(ErrorCode.Validation, again.Error.Code);
        Assert.Equal(10, await QuantityAsync(variant, location));
    }

    [Fact]
    public async Task ReverseAsync_UnknownSale_ReturnsNotFoundAsync()
    {
        Result<Guid> result = await ReverseAsync(NewKey(), Guid.NewGuid(), null);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task RecordReturnAsync_AfterTheSaleWasReversed_IsRefusedAndRestocksNothingAsync()
    {
        (Guid location, Guid variant) = await SeedQuantityVariantAsync(10);
        (Guid saleId, Guid lineId) = await SellAsync(location, variant, 3);
        Assert.True((await ReverseAsync(NewKey(), saleId, null)).IsSuccess);

        Result<Guid> result = await ReturnAsync(NewKey(), saleId, lineId, 1, "Restock", location);

        Assert.Equal(ErrorCode.SaleAlreadyReversed, result.Error.Code);
        Assert.Equal(10, await QuantityAsync(variant, location));
    }

    private static string NewKey() => $"key-{Guid.NewGuid():N}";

    private PenguinPlankDbContext NewContext(ActorContext actor)
    {
        DbContextOptions<PenguinPlankDbContext> options =
            new DbContextOptionsBuilder<PenguinPlankDbContext>()
                .UseSqlServer(_fixture.ConnectionString)
                .AddInterceptors(new AuditSaveChangesInterceptor(new FixedActorAccessor(actor), TimeProvider.System))
                .Options;
        return new PenguinPlankDbContext(options);
    }

    private async Task<Result<Guid>> ReverseAsync(string key, Guid saleId, string? reason, ActorContext? actor = null)
    {
        ActorContext caller = actor ?? s_owner;
        await using PenguinPlankDbContext context = NewContext(caller);
        var runner = new EfTransactionRunner(context);
        var identifiers = new GuidIdentifierGenerator();
        var stock = new EfStockCommandService(context, runner, identifiers, TimeProvider.System);
        var useCase = new ReverseSaleUseCase(
            new EfSaleReversalStore(context, identifiers, TimeProvider.System),
            stock,
            runner,
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)),
            TimeProvider.System,
            TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId));
        return await useCase.ReverseAsync(new ReverseSaleRequest { SaleId = saleId, Reason = reason }, key, caller, CancellationToken.None);
    }

    private async Task<Result<Guid>> ReturnAsync(
        string key,
        Guid saleId,
        Guid lineId,
        int quantity,
        string disposition,
        Guid? locationId,
        decimal refund = 10m)
    {
        await using PenguinPlankDbContext context = NewContext(s_staff);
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
        return await useCase.RecordAsync(
            new RecordReturnRequest
            {
                SaleId = saleId,
                SaleLineId = lineId,
                Quantity = quantity,
                RefundAmount = refund,
                Disposition = disposition,
                LocationId = locationId,
            },
            key,
            s_staff,
            CancellationToken.None);
    }

    private async Task<Result<Guid>> TrySellAsync(Guid locationId, Guid variantId, int quantity, Guid? pieceId)
    {
        await using PenguinPlankDbContext context = NewContext(s_staff);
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

    private async Task<SaleSnapshot> SnapshotAsync(Guid saleId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Sale sale = await verify.Sales.AsNoTracking().SingleAsync(candidate => candidate.Id == saleId);
        SaleLine line = await verify.SaleLines.AsNoTracking().SingleAsync(candidate => candidate.SaleId == saleId);
        Guid movementId = sale.MovementId!.Value;
        InventoryMovement movement = await verify.InventoryMovements.AsNoTracking().SingleAsync(candidate => candidate.Id == movementId);
        InventoryMovementLine movementLine = await verify.InventoryMovementLines.AsNoTracking()
            .SingleAsync(candidate => candidate.InventoryMovementId == movementId);
        return new SaleSnapshot(
            Convert.ToBase64String(sale.RowVersion),
            sale.GrandTotal,
            sale.ReversalOfSaleId,
            Convert.ToBase64String(line.RowVersion),
            line.Quantity,
            movement.MovementType,
            movement.SourceLocationId,
            movementLine.Quantity);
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

    private async Task<Guid> InsertLocationAsync(LocationType type)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var location = new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = $"LOC-{Guid.NewGuid():N}",
            Name = "Test location",
            Type = type,
            ActiveFlag = true,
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

    private sealed record SaleSnapshot(
        string SaleRowVersion,
        decimal GrandTotal,
        Guid? ReversalOfSaleId,
        string LineRowVersion,
        int LineQuantity,
        string MovementType,
        Guid? MovementSource,
        int MovementLineQuantity);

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
