using CsCheck;
using IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Persistence;

/// <summary>
/// Property 46 (requirements 10.8, 10.10, 10.11) on real SQL Server: for any sold quantity and any partial returns
/// (Restock, Quarantine and Scrap, in any split within the sold quantity), an Owner reversal leaves the original
/// Sale, SaleLine and movement rows unchanged, compensates exactly the unreturned quantity at the pre-sale Location,
/// refuses a second reversal with <see cref="ErrorCode.SaleAlreadyReversed"/> without a new movement, and every balance
/// still equals the replay of the ledger. Stock is received through the ledger. Iterations run one at a time, because the reconciliation reads the whole database, and each uses fresh rows.
/// </summary>
public sealed class SaleReversalPropertyTests : IClassFixture<SqlServerDatabaseFixture>
{
    private const int Iterations = 25;
    private static readonly Guid s_quarantine = PhaseBReferenceData.QuarantineLocationId;
    private readonly SqlServerDatabaseFixture _fixture;

    public SaleReversalPropertyTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ReverseAsync_AnySoldQuantityWithAnyPartialReturns_CompensatesOnlyTheUnreturnedQuantityAsync()
    {
        var data = new LedgerTestData(_fixture.CreateContext);
        var flow = new SalesFlowHarness(_fixture.ConnectionString);

        await Gen.Select(Gen.Int[1, 8], Gen.Int[0, 8], Gen.Int[0, 8], Gen.Int[0, 8], Gen.Int[0, 3]).SampleAsync(
            async sample =>
            {
                (int sold, int restockDraw, int quarantineDraw, int scrapDraw, int surplus) = sample;
                int restocked = restockDraw % (sold + 1);
                int quarantined = quarantineDraw % (sold - restocked + 1);
                int scrapped = scrapDraw % (sold - restocked - quarantined + 1);
                int returned = restocked + quarantined + scrapped;
                int opening = sold + surplus;

                Guid location = await data.InsertLocationAsync();
                Guid variant = await data.InsertVariantAsync(TrackingMode.Quantity);
                Assert.True((await flow.ReceiveAsync(location, variant, opening)).IsSuccess);
                Result<Guid> sale = await flow.RecordSaleAsync(SalesFlowHarness.NewKey(), location, SalesFlowHarness.Line(variant, sold));
                Assert.True(sale.IsSuccess);
                Guid lineId = await LineIdAsync(sale.Value);
                if (restocked > 0)
                {
                    Assert.True((await flow.ReturnAsync(SalesFlowHarness.NewKey(), sale.Value, lineId, restocked, "Restock", location)).IsSuccess);
                }

                if (quarantined > 0)
                {
                    Assert.True((await flow.ReturnAsync(SalesFlowHarness.NewKey(), sale.Value, lineId, quarantined, "Quarantine", null)).IsSuccess);
                }

                if (scrapped > 0)
                {
                    Assert.True((await flow.ReturnAsync(SalesFlowHarness.NewKey(), sale.Value, lineId, scrapped, "Scrap", null, "Cracked")).IsSuccess);
                }

                SaleRows before = await ReadRowsAsync(sale.Value);
                int unreturned = SaleReversalPolicy.CalculateReversibleQuantities([new SaleLineSnapshot(sold, returned)], false).Value[0];
                Assert.Equal(sold - returned, unreturned);

                Result<Guid> reversal = await flow.ReverseAsync(SalesFlowHarness.NewKey(), sale.Value);

                Assert.True(reversal.IsSuccess);
                Assert.Equal(before, await ReadRowsAsync(sale.Value));
                await using (PenguinPlankDbContext verify = _fixture.CreateContext())
                {
                    Sale reversalSale = await verify.Sales.AsNoTracking().SingleAsync(candidate => candidate.Id == reversal.Value);
                    Assert.Equal(sale.Value, reversalSale.ReversalOfSaleId);
                    Assert.Null(reversalSale.CostSnapshot);
                    if (unreturned == 0)
                    {
                        Assert.Null(reversalSale.MovementId);
                    }
                    else
                    {
                        InventoryMovementLine compensation = await verify.InventoryMovementLines.AsNoTracking()
                            .SingleAsync(line => line.InventoryMovementId == reversalSale.MovementId);
                        Assert.Equal(unreturned, compensation.Quantity);
                        Assert.Equal(variant, compensation.VariantId);
                        InventoryMovement movement = await verify.InventoryMovements.AsNoTracking()
                            .SingleAsync(candidate => candidate.Id == reversalSale.MovementId);
                        Assert.Equal(location, movement.DestinationLocationId);
                    }
                }

                Assert.Equal(opening - sold + restocked + unreturned, await flow.QuantityAsync(variant, location));
                Assert.Equal(quarantined, await flow.QuantityAsync(variant, s_quarantine));

                int movementsAfterReversal = await CountMovementsAsync(location);
                Result<Guid> second = await flow.ReverseAsync(SalesFlowHarness.NewKey(), sale.Value);
                Assert.Equal(ErrorCode.SaleAlreadyReversed, second.Error.Code);
                Assert.Equal(movementsAfterReversal, await CountMovementsAsync(location));

                Assert.Empty(await LedgerReconciliation.FindMismatchesAsync(_fixture.ConnectionString, CancellationToken.None));
            },
            iter: Iterations,
            threads: 1);
    }

    private async Task<Guid> LineIdAsync(Guid saleId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.SaleLines.Where(line => line.SaleId == saleId).Select(line => line.Id).SingleAsync();
    }

    private async Task<int> CountMovementsAsync(Guid locationId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.InventoryMovements.CountAsync(movement =>
            movement.SourceLocationId == locationId || movement.DestinationLocationId == locationId);
    }

    private async Task<SaleRows> ReadRowsAsync(Guid saleId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Sale sale = await verify.Sales.AsNoTracking().SingleAsync(candidate => candidate.Id == saleId);
        SaleLine line = await verify.SaleLines.AsNoTracking().SingleAsync(candidate => candidate.SaleId == saleId);
        InventoryMovement movement = await verify.InventoryMovements.AsNoTracking().SingleAsync(candidate => candidate.Id == sale.MovementId);
        InventoryMovementLine movementLine = await verify.InventoryMovementLines.AsNoTracking()
            .SingleAsync(candidate => candidate.InventoryMovementId == movement.Id);
        return new SaleRows(
            Convert.ToBase64String(sale.RowVersion),
            sale.GrandTotal,
            sale.ReversalOfSaleId,
            sale.CostSnapshot,
            Convert.ToBase64String(line.RowVersion),
            line.Quantity,
            line.CostSnapshot,
            movement.MovementType,
            movement.SourceLocationId,
            movementLine.Quantity);
    }

    private sealed record SaleRows(
        string SaleRowVersion,
        decimal GrandTotal,
        Guid? ReversalOfSaleId,
        decimal? SaleCostSnapshot,
        string LineRowVersion,
        int LineQuantity,
        decimal? LineCostSnapshot,
        string MovementType,
        Guid? MovementSource,
        int MovementLineQuantity);
}
