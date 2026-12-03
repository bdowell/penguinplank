using CsCheck;
using IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Catalog.Persistence;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Catalog.Persistence;
using PenguinPlank.Infrastructure.Inventory;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Persistence;

/// <summary>
/// Stock-ledger properties and atomicity checks for <see cref="EfStockCommandService"/> against real SQL Server and
/// the actual migrations. Property 3 (requirements 1.6, 2.2, 2.6), Property 4 (2.1, 2.3), Property 5 (2.2, 8.2),
/// Property 10 (2.10), Property 11 (1.11, 1.12, 8.12), Property 13 (1.14), Property 14 (1.15) and the atomicity,
/// append-only and archived-record checks (1.4, 1.7, 1.8, 1.13, 2.8). Each property iteration arranges fresh rows
/// with new identifiers in the class database, so iterations cannot see each other's stock. SQL-backed properties
/// use fewer iterations than pure properties because each iteration is a set of database round trips.
/// </summary>
public sealed class StockLedgerIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private const int Iterations = 30;
    private static readonly ActorContext s_actor = new(Guid.NewGuid(), Role.Owner);
    private readonly SqlServerDatabaseFixture _fixture;
    private readonly LedgerTestData _data;

    public StockLedgerIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
        _data = new LedgerTestData(fixture.CreateContext);
    }

    private enum DecreaseCommand
    {
        Transfer,
        Damage,
        Donation,
        NegativeAdjustment,
    }

    private enum IncreaseCommand
    {
        Receipt,
        PositiveAdjustment,
    }

    [Fact]
    public async Task DecreasingCommands_AnyStockAndQuantity_NeverDriveBalanceBelowZeroAsync()
    {
        Gen<(int Stock, int Quantity, DecreaseCommand Command)> gen =
            Gen.Select(Gen.Int[0, 12], Gen.Int[1, 15], Gen.Enum<DecreaseCommand>(), (stock, quantity, command) => (stock, quantity, command));

        await gen.SampleAsync(
            async sample =>
            {
                Guid source = await _data.InsertLocationAsync();
                Guid destination = await _data.InsertLocationAsync();
                Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
                await _data.InsertBalanceAsync(variant, source, sample.Stock);

                Result<Guid> result = await RunDecreaseAsync(sample.Command, source, destination, variant, sample.Quantity);

                int remaining = await _data.ReadQuantityAsync(variant, source);
                Assert.True(remaining >= 0);
                if (sample.Quantity <= sample.Stock)
                {
                    Assert.True(result.IsSuccess);
                    Assert.Equal(sample.Stock - sample.Quantity, remaining);
                    Assert.Equal(1, await _data.CountMovementsAsync(source));
                }
                else
                {
                    Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code);
                    Assert.Equal(sample.Stock, remaining);
                    Assert.Equal(0, await _data.CountMovementsAsync(source));
                    Assert.Equal(0, await _data.ReadQuantityAsync(variant, destination));
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task IncreasingCommands_AnyInitialStock_RaiseBalanceByExactlyTheSignedQuantityAsync()
    {
        Gen<(int Initial, int Quantity, IncreaseCommand Command)> gen =
            Gen.Select(Gen.Int[0, 12], Gen.Int[1, 40], Gen.Enum<IncreaseCommand>(), (initial, quantity, command) => (initial, quantity, command));

        await gen.SampleAsync(
            async sample =>
            {
                Guid location = await _data.InsertLocationAsync();
                Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
                if (sample.Initial > 0)
                {
                    await _data.InsertBalanceAsync(variant, location, sample.Initial);
                }

                Result<Guid> result = sample.Command == IncreaseCommand.Receipt
                    ? await ReceiveAsync(location, variant, sample.Quantity)
                    : await AdjustAsync(location, variant, sample.Quantity);

                Assert.True(result.IsSuccess);
                Assert.Equal(sample.Initial + sample.Quantity, await _data.ReadQuantityAsync(variant, location));
                await using PenguinPlankDbContext verify = _fixture.CreateContext();
                InventoryMovementLine line = await verify.InventoryMovementLines.AsNoTracking()
                    .SingleAsync(l => l.InventoryMovementId == result.Value);
                Assert.Equal(sample.Quantity, line.Quantity);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task TransferAsync_AnyStockAndQuantity_PreservesTotalAcrossLocationsAsync()
    {
        Gen<(int SourceStock, int DestinationStock, int Quantity)> gen =
            Gen.Select(Gen.Int[0, 12], Gen.Int[0, 12], Gen.Int[1, 15], (source, destination, quantity) => (source, destination, quantity));

        await gen.SampleAsync(
            async sample =>
            {
                Guid source = await _data.InsertLocationAsync();
                Guid destination = await _data.InsertLocationAsync();
                Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
                await _data.InsertBalanceAsync(variant, source, sample.SourceStock);
                if (sample.DestinationStock > 0)
                {
                    await _data.InsertBalanceAsync(variant, destination, sample.DestinationStock);
                }

                Result<Guid> result = await TransferAsync(source, destination, variant, sample.Quantity);

                int total = await _data.ReadQuantityAsync(variant, source) + await _data.ReadQuantityAsync(variant, destination);
                Assert.Equal(sample.SourceStock + sample.DestinationStock, total);
                Assert.Equal(sample.Quantity <= sample.SourceStock, result.IsSuccess);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task TransferAsync_ConcurrentCommandsOnOneBalance_NeverOversellAsync()
    {
        Gen<(int Stock, int Commands, int Quantity)> gen =
            Gen.Select(Gen.Int[1, 8], Gen.Int[2, 6], Gen.Int[1, 3], (stock, commands, quantity) => (stock, commands, quantity));

        await gen.SampleAsync(
            async sample =>
            {
                Guid source = await _data.InsertLocationAsync();
                Guid destination = await _data.InsertLocationAsync();
                Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
                await _data.InsertBalanceAsync(variant, source, sample.Stock);

                Result<Guid>[] results = await Task.WhenAll(
                    Enumerable.Range(0, sample.Commands).Select(_ => TransferAsync(source, destination, variant, sample.Quantity)));

                int successes = results.Count(result => result.IsSuccess);
                int remaining = await _data.ReadQuantityAsync(variant, source);
                Assert.True(successes * sample.Quantity <= sample.Stock);
                Assert.Equal(Math.Min(sample.Commands, sample.Stock / sample.Quantity), successes);
                Assert.Equal(sample.Stock - (successes * sample.Quantity), remaining);
                Assert.Equal(successes * sample.Quantity, await _data.ReadQuantityAsync(variant, destination));
                Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code));
            },
            iter: Iterations);
    }

    [Fact]
    public async Task TransferAsync_RandomMoveSequence_KeepsPieceAtLatestMovementDestinationAsync()
    {
        const int locationCount = 3;
        Gen<(int Source, int Destination)[]> gen =
            Gen.Select(Gen.Int[0, locationCount - 1], Gen.Int[1, locationCount - 1], (source, offset) => (source, (source + offset) % locationCount))
                .Array[1, 8];

        await gen.SampleAsync(
            async moves =>
            {
                var clock = new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
                Guid[] locations = [await _data.InsertLocationAsync(), await _data.InsertLocationAsync(), await _data.InsertLocationAsync()];
                Guid variant = await _data.InsertVariantAsync(TrackingMode.Serialized);
                Guid piece = await _data.InsertPieceAsync(variant);
                Result<Guid> received = await ReceivePieceAsync(locations[0], variant, piece, clock);
                Assert.True(received.IsSuccess);
                int current = 0;

                foreach ((int source, int destination) in moves)
                {
                    clock.Advance(TimeSpan.FromSeconds(1));
                    Result<Guid> result = await TransferPieceAsync(locations[source], locations[destination], variant, piece, clock);

                    Assert.Equal(source == current, result.IsSuccess);
                    if (result.IsSuccess)
                    {
                        current = destination;
                    }
                    else
                    {
                        Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
                    }

                    await AssertPieceIsOnlyAtLatestDestinationAsync(piece, variant, locations, current);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task GetVariantFactsAsync_AfterAnyMovements_ReportsStockHistoryPermanentlyAsync()
    {
        Gen<int> gen = Gen.Int[1, 4];

        await gen.SampleAsync(
            async furtherMovements =>
            {
                Guid location = await _data.InsertLocationAsync();
                Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
                Assert.False(await HasStockHistoryAsync(variant));

                Assert.True((await ReceiveAsync(location, variant, 5)).IsSuccess);
                Assert.True(await HasStockHistoryAsync(variant));

                for (int index = 0; index < furtherMovements; index++)
                {
                    Guid other = await _data.InsertLocationAsync();
                    Assert.True((await TransferAsync(location, other, variant, 1)).IsSuccess);
                    Assert.True(await HasStockHistoryAsync(variant));
                }

                Assert.False(await HasStockHistoryAsync(await _data.InsertVariantAsync(TrackingMode.Quantity)));
            },
            iter: Iterations);
    }

    [Fact]
    public async Task TransferAsync_AnyUnitCost_CarriesCostUnchangedAndNeverRecalculatesAsync()
    {
        Gen<(int SourceCostCents, int DestinationCostCents, bool DestinationHasBalance, int Quantity)> gen =
            Gen.Select(
                Gen.Int[0, 200000],
                Gen.Int[0, 200000],
                Gen.Bool,
                Gen.Int[1, 5],
                (sourceCents, destinationCents, hasBalance, quantity) => (sourceCents, destinationCents, hasBalance, quantity));

        await gen.SampleAsync(
            async sample =>
            {
                decimal sourceCost = sample.SourceCostCents / 100m;
                decimal destinationCost = sample.DestinationCostCents / 100m;
                Guid source = await _data.InsertLocationAsync();
                Guid destination = await _data.InsertLocationAsync();
                Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
                await _data.InsertBalanceAsync(variant, source, 10, sourceCost);
                if (sample.DestinationHasBalance)
                {
                    await _data.InsertBalanceAsync(variant, destination, 3, destinationCost);
                }

                Result<Guid> result = await TransferAsync(source, destination, variant, sample.Quantity);

                Assert.True(result.IsSuccess);
                Assert.Equal(sourceCost, await ReadUnitCostAsync(variant, source));
                decimal expectedDestinationCost = sample.DestinationHasBalance ? destinationCost : sourceCost;
                Assert.Equal(expectedDestinationCost, await ReadUnitCostAsync(variant, destination));
            },
            iter: Iterations);
    }

    [Fact]
    public async Task TransferAsync_FailureAfterBalanceWrites_LeavesNoMovementOrBalanceChangeAsync()
    {
        Guid source = await _data.InsertLocationAsync();
        Guid destination = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        await _data.InsertBalanceAsync(variant, source, 10);
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var service = new EfStockCommandService(context, new EfTransactionRunner(context), new ThrowingIdentifierGenerator(), TimeProvider.System);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TransferAsync(
            new TransferStockRequest
            {
                SourceLocationId = source,
                DestinationLocationId = destination,
                Lines = [new StockLineRequest { VariantId = variant, Quantity = 4 }],
            },
            s_actor,
            CancellationToken.None));

        Assert.Equal(10, await _data.ReadQuantityAsync(variant, source));
        Assert.Equal(0, await _data.ReadQuantityAsync(variant, destination));
        Assert.Equal(0, await _data.CountMovementsAsync(source));
        Assert.Equal(0, await _data.CountMovementLinesAsync(variant));
    }

    [Fact]
    public async Task ReceiveAsync_ThenEditingLedgerLine_IsRejectedAndBalanceStillReconcilesAsync()
    {
        Guid location = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        Result<Guid> received = await ReceiveAsync(location, variant, 6);
        Assert.True(received.IsSuccess);

        await using (PenguinPlankDbContext edit = _fixture.CreateContext())
        {
            InventoryMovementLine line = await edit.InventoryMovementLines.SingleAsync(l => l.InventoryMovementId == received.Value);
            line.Quantity = 60;
            await Assert.ThrowsAsync<DbUpdateException>(() => edit.SaveChangesAsync());
        }

        await using (PenguinPlankDbContext remove = _fixture.CreateContext())
        {
            remove.InventoryMovements.Remove(await remove.InventoryMovements.SingleAsync(m => m.Id == received.Value));
            await Assert.ThrowsAsync<DbUpdateException>(() => remove.SaveChangesAsync());
        }

        Assert.Equal(6, await _data.ReadQuantityAsync(variant, location));
        IReadOnlyList<LedgerMismatch> mismatches = await LedgerReconciliation.FindMismatchesAsync(_fixture.ConnectionString, CancellationToken.None);
        Assert.DoesNotContain(mismatches, mismatch => mismatch.VariantId == variant);
    }

    [Fact]
    public async Task ReceiveAsync_ArchivedPiece_RejectsAndWritesNothingAsync()
    {
        Guid location = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Serialized);
        Guid piece = await _data.InsertPieceAsync(variant, active: false);

        Result<Guid> result = await ReceivePieceAsync(location, variant, piece, TimeProvider.System);

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Equal(0, await _data.ReadQuantityAsync(variant, location));
        Assert.Equal(0, await _data.CountMovementsAsync(location));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Null((await verify.ProductPieces.AsNoTracking().SingleAsync(p => p.Id == piece)).CurrentLocationId);
    }

    [Fact]
    public async Task TransferAsync_ArchivedVariant_RejectsAndLeavesBalancesUnchangedAsync()
    {
        Guid source = await _data.InsertLocationAsync();
        Guid destination = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity, active: false);
        await _data.InsertBalanceAsync(variant, source, 4);

        Result<Guid> result = await TransferAsync(source, destination, variant, 2);

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Equal(4, await _data.ReadQuantityAsync(variant, source));
        Assert.Equal(0, await _data.ReadQuantityAsync(variant, destination));
        Assert.Equal(0, await _data.CountMovementsAsync(source));
    }

    private static StockLineRequest Line(Guid variantId, int quantity) =>
        new() { VariantId = variantId, Quantity = quantity };

    private static EfStockCommandService CreateService(PenguinPlankDbContext context, TimeProvider timeProvider) =>
        new(context, new EfTransactionRunner(context), new GuidIdentifierGenerator(), timeProvider);

    private async Task<Result<Guid>> RunDecreaseAsync(DecreaseCommand command, Guid source, Guid destination, Guid variant, int quantity)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        EfStockCommandService service = CreateService(context, TimeProvider.System);
        StockLineRequest[] lines = [Line(variant, quantity)];
        return command switch
        {
            DecreaseCommand.Transfer => await service.TransferAsync(
                new TransferStockRequest { SourceLocationId = source, DestinationLocationId = destination, Lines = lines },
                s_actor,
                CancellationToken.None),
            DecreaseCommand.Damage => await service.RecordDamageOrDonationAsync(
                new DamageOrDonationRequest { MovementType = MovementType.Damage, SourceLocationId = source, Lines = lines },
                s_actor,
                CancellationToken.None),
            DecreaseCommand.Donation => await service.RecordDamageOrDonationAsync(
                new DamageOrDonationRequest { MovementType = MovementType.Donation, SourceLocationId = source, Lines = lines },
                s_actor,
                CancellationToken.None),
            _ => await service.AdjustAsync(
                new AdjustStockRequest { LocationId = source, VariantId = variant, SignedQuantity = -quantity, Reason = "Recount" },
                s_actor,
                CancellationToken.None),
        };
    }

    private async Task<Result<Guid>> ReceiveAsync(Guid locationId, Guid variantId, int quantity)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await CreateService(context, TimeProvider.System).ReceiveAsync(
            new ReceiveStockRequest { LocationId = locationId, Lines = [Line(variantId, quantity)] },
            s_actor,
            CancellationToken.None);
    }

    private async Task<Result<Guid>> AdjustAsync(Guid locationId, Guid variantId, int signedQuantity)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await CreateService(context, TimeProvider.System).AdjustAsync(
            new AdjustStockRequest { LocationId = locationId, VariantId = variantId, SignedQuantity = signedQuantity, Reason = "Found stock" },
            s_actor,
            CancellationToken.None);
    }

    private async Task<Result<Guid>> TransferAsync(Guid sourceId, Guid destinationId, Guid variantId, int quantity)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await CreateService(context, TimeProvider.System).TransferAsync(
            new TransferStockRequest { SourceLocationId = sourceId, DestinationLocationId = destinationId, Lines = [Line(variantId, quantity)] },
            s_actor,
            CancellationToken.None);
    }

    private async Task<Result<Guid>> ReceivePieceAsync(Guid locationId, Guid variantId, Guid pieceId, TimeProvider timeProvider)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await CreateService(context, timeProvider).ReceiveAsync(
            new ReceiveStockRequest
            {
                LocationId = locationId,
                Lines = [new StockLineRequest { VariantId = variantId, PieceId = pieceId, Quantity = 1 }],
            },
            s_actor,
            CancellationToken.None);
    }

    private async Task<Result<Guid>> TransferPieceAsync(Guid sourceId, Guid destinationId, Guid variantId, Guid pieceId, TimeProvider timeProvider)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await CreateService(context, timeProvider).TransferAsync(
            new TransferStockRequest
            {
                SourceLocationId = sourceId,
                DestinationLocationId = destinationId,
                Lines = [new StockLineRequest { VariantId = variantId, PieceId = pieceId, Quantity = 1 }],
            },
            s_actor,
            CancellationToken.None);
    }

    private async Task AssertPieceIsOnlyAtLatestDestinationAsync(Guid pieceId, Guid variantId, Guid[] locations, int currentIndex)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Guid? pieceLocation = await verify.ProductPieces.AsNoTracking()
            .Where(p => p.Id == pieceId)
            .Select(p => p.CurrentLocationId)
            .SingleAsync();
        Guid? latestDestination = await (
            from line in verify.InventoryMovementLines.AsNoTracking()
            join movement in verify.InventoryMovements.AsNoTracking() on line.InventoryMovementId equals movement.Id
            where line.PieceId == pieceId
            orderby movement.MovementDate descending
            select movement.DestinationLocationId).FirstAsync();

        Assert.Equal(locations[currentIndex], pieceLocation);
        Assert.Equal(pieceLocation, latestDestination);
        for (int index = 0; index < locations.Length; index++)
        {
            Assert.Equal(index == currentIndex ? 1 : 0, await _data.ReadQuantityAsync(variantId, locations[index]));
        }
    }

    private async Task<bool> HasStockHistoryAsync(Guid variantId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        VariantFacts? facts = await new EfCatalogVariantStore(context).GetVariantFactsAsync(variantId, CancellationToken.None);
        return Assert.IsType<VariantFacts>(facts).HasStockHistory;
    }

    private async Task<decimal> ReadUnitCostAsync(Guid variantId, Guid locationId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.InventoryBalances.AsNoTracking()
            .Where(b => b.VariantId == variantId && b.LocationId == locationId)
            .Select(b => b.UnitCost)
            .SingleAsync();
    }

    private sealed class ThrowingIdentifierGenerator : IIdentifierGenerator
    {
        public Guid NewId() => throw new InvalidOperationException("Injected failure after the source balance was decreased.");
    }
}
