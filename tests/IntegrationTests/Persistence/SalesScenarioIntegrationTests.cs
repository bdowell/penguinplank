using IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Persistence;

/// <summary>
/// Master scenarios 4, 5 and 6 on real SQL Server through the real use cases and stores (requirements 9.7, 9.8, 18.4,
/// 18.5, 18.6). Scenario 5 also covers a batch completion retried under the same key; that half is asserted by
/// <c>CompleteBatchUseCaseIntegrationTests.CompleteAsync_RetryWithSameKey_ReplaysWithoutSecondPiecesMovementOrBalanceAsync</c>
/// and the matching HTTP test in <c>ProductionBatchCompletionApiTests</c>. All stock here enters through the ledger, so
/// each test can reconcile every balance with the replayed ledger.
/// </summary>
public sealed class SalesScenarioIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly Guid s_quarantine = PhaseBReferenceData.QuarantineLocationId;
    private readonly SqlServerDatabaseFixture _fixture;
    private readonly LedgerTestData _data;
    private readonly SalesFlowHarness _flow;

    public SalesScenarioIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
        _data = new LedgerTestData(fixture.CreateContext);
        _flow = new SalesFlowHarness(fixture.ConnectionString);
    }

    [Fact]
    public async Task RecordEventSaleAsync_TwoClientsSellTheLastUnitAtAnEvent_AcceptExactlyOneAsync()
    {
        Guid workshop = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        (Guid eventId, Guid eventLocation) = await InsertEventAsync();
        Assert.True((await _flow.ReceiveAsync(workshop, variant, 5)).IsSuccess);
        Assert.True((await _flow.TransferAsync(workshop, eventLocation, variant, 1)).IsSuccess);

        Result<Guid>[] results = await Task.WhenAll(
            _flow.RecordEventSaleAsync(SalesFlowHarness.NewKey(), eventId, SalesFlowHarness.Line(variant, 1)),
            _flow.RecordEventSaleAsync(SalesFlowHarness.NewKey(), eventId, SalesFlowHarness.Line(variant, 1)));

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Result<Guid> refused = Assert.Single(results, result => result.IsFailure);
        Assert.Equal(ErrorCode.InsufficientStock, refused.Error.Code);
        Assert.Equal(0, await _flow.QuantityAsync(variant, eventLocation));
        Assert.Equal(4, await _flow.QuantityAsync(variant, workshop));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.SaleLines.CountAsync(line => line.VariantId == variant));
        Assert.Empty(await LedgerReconciliation.FindMismatchesAsync(_fixture.ConnectionString, CancellationToken.None));
    }

    [Fact]
    public async Task RecordSaleAsync_RetriedWithTheSameKey_HasOneEconomicResultAsync()
    {
        Guid workshop = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        Assert.True((await _flow.ReceiveAsync(workshop, variant, 5)).IsSuccess);
        string key = SalesFlowHarness.NewKey();

        Result<Guid> first = await _flow.RecordSaleAsync(key, workshop, SalesFlowHarness.Line(variant, 2));
        Result<Guid> retry = await _flow.RecordSaleAsync(key, workshop, SalesFlowHarness.Line(variant, 2));
        Result<Guid> changed = await _flow.RecordSaleAsync(key, workshop, SalesFlowHarness.Line(variant, 3));

        Assert.True(first.IsSuccess);
        Assert.Equal(first.Value, retry.Value);
        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        Assert.Equal(3, await _flow.QuantityAsync(variant, workshop));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.SaleLines.CountAsync(line => line.VariantId == variant));
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.RelatedSaleId == first.Value));
        Assert.Empty(await LedgerReconciliation.FindMismatchesAsync(_fixture.ConnectionString, CancellationToken.None));
    }

    [Fact]
    public async Task ReverseAsync_AfterRestockAndQuarantineReturns_BalancesReconcileToTheLedgerAsync()
    {
        Guid workshop = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        Assert.True((await _flow.ReceiveAsync(workshop, variant, 10)).IsSuccess);
        Result<Guid> sale = await _flow.RecordSaleAsync(SalesFlowHarness.NewKey(), workshop, SalesFlowHarness.Line(variant, 6));
        Assert.True(sale.IsSuccess);
        Guid lineId;
        await using (PenguinPlankDbContext read = _fixture.CreateContext())
        {
            lineId = await read.SaleLines.Where(line => line.SaleId == sale.Value).Select(line => line.Id).SingleAsync();
        }

        Assert.True((await _flow.ReturnAsync(SalesFlowHarness.NewKey(), sale.Value, lineId, 2, "Restock", workshop)).IsSuccess);
        Assert.True((await _flow.ReturnAsync(SalesFlowHarness.NewKey(), sale.Value, lineId, 1, "Quarantine", null)).IsSuccess);
        Assert.Equal(6, await _flow.QuantityAsync(variant, workshop));
        Assert.Equal(1, await _flow.QuantityAsync(variant, s_quarantine));

        Result<Guid> reversal = await _flow.ReverseAsync(SalesFlowHarness.NewKey(), sale.Value);
        Result<Guid> second = await _flow.ReverseAsync(SalesFlowHarness.NewKey(), sale.Value);

        Assert.True(reversal.IsSuccess);
        Assert.Equal(ErrorCode.SaleAlreadyReversed, second.Error.Code);
        Assert.Equal(9, await _flow.QuantityAsync(variant, workshop));
        Assert.Equal(1, await _flow.QuantityAsync(variant, s_quarantine));
        Assert.Empty(await LedgerReconciliation.FindMismatchesAsync(_fixture.ConnectionString, CancellationToken.None));
        Assert.True(await LedgerReconciliation.CountLedgerLinesAsync(_fixture.ConnectionString, CancellationToken.None) > 0);
    }

    private async Task<(Guid EventId, Guid LocationId)> InsertEventAsync()
    {
        DateTimeOffset date = new(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7));
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var marketEvent = new Event
        {
            Id = Guid.NewGuid(),
            Name = $"Market {Guid.NewGuid():N}",
            Timezone = "America/Los_Angeles",
            StartDate = date,
            EndDate = date,
            Status = EventStatusNames.ToStored(EventStatus.InProgress),
        };
        var location = new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = $"LOC-{Guid.NewGuid():N}",
            Name = "Event location",
            Type = LocationType.Event,
            EventId = marketEvent.Id,
        };
        context.Events.Add(marketEvent);
        context.Locations.Add(location);
        await context.SaveChangesAsync();
        return (marketEvent.Id, location.Id);
    }
}
