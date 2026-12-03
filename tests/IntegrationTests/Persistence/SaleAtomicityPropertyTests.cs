using CsCheck;
using IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Property 38 (requirement 9.5) on real SQL Server: a multi-line sale is recorded if and only if every line fits the
/// on-hand quantity at the sale Location; if any line does not, the whole sale is refused with
/// <see cref="ErrorCode.InsufficientStock"/> and no balance, ledger entry, Sale or SaleLine changes, including for the
/// lines that would have succeeded alone. Property 42 (requirement 9.13): every Sale and SaleLine that is recorded
/// keeps its <c>CostSnapshot</c> as <see langword="null"/>, never as zero. Iterations run one at a time, because the reconciliation reads the whole database, and each uses fresh rows.
/// </summary>
public sealed class SaleAtomicityPropertyTests : IClassFixture<SqlServerDatabaseFixture>
{
    private const int Iterations = 30;
    private readonly SqlServerDatabaseFixture _fixture;

    public SaleAtomicityPropertyTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task RecordSaleAsync_AnyMultiLineSale_IsAllOrNothingOnInsufficientStockAsync()
    {
        var data = new LedgerTestData(_fixture.CreateContext);
        var flow = new SalesFlowHarness(_fixture.ConnectionString);
        Gen<(int OnHand, int Requested)> genLine = Gen.Select(Gen.Int[0, 5], Gen.Int[1, 6], (onHand, requested) => (onHand, requested));

        await genLine.List[2, 4].SampleAsync(
            async specs =>
            {
                Guid location = await data.InsertLocationAsync();
                var variants = new List<Guid>();
                foreach ((int onHand, _) in specs)
                {
                    Guid variant = await data.InsertVariantAsync(TrackingMode.Quantity);
                    variants.Add(variant);
                    if (onHand > 0)
                    {
                        Assert.True((await flow.ReceiveAsync(location, variant, onHand)).IsSuccess);
                    }
                }

                int movementsBefore = await CountMovementsAsync(location);
                SaleLineRequest[] lines =
                [
                    .. specs.Select((spec, index) => SalesFlowHarness.Line(variants[index], spec.Requested)),
                ];

                Result<Guid> result = await flow.RecordSaleAsync(SalesFlowHarness.NewKey(), location, lines);

                bool everyLineFits = specs.All(spec => spec.Requested <= spec.OnHand);
                await using PenguinPlankDbContext verify = _fixture.CreateContext();
                if (everyLineFits)
                {
                    Assert.True(result.IsSuccess);
                    for (int index = 0; index < specs.Count; index++)
                    {
                        Assert.Equal(specs[index].OnHand - specs[index].Requested, await flow.QuantityAsync(variants[index], location));
                    }

                    Sale sale = await verify.Sales.AsNoTracking().SingleAsync(candidate => candidate.Id == result.Value);
                    SaleLine[] savedLines = await verify.SaleLines.AsNoTracking().Where(line => line.SaleId == sale.Id).ToArrayAsync();
                    Assert.Equal(specs.Count, savedLines.Length);
                    Assert.Equal(movementsBefore + 1, await CountMovementsAsync(location));
                    Assert.Null(sale.CostSnapshot);
                    Assert.All(savedLines, line => Assert.Null(line.CostSnapshot));
                }
                else
                {
                    Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code);
                    for (int index = 0; index < specs.Count; index++)
                    {
                        Assert.Equal(specs[index].OnHand, await flow.QuantityAsync(variants[index], location));
                    }

                    Assert.False(await verify.SaleLines.AnyAsync(line => variants.Contains(line.VariantId)));
                    Assert.Equal(movementsBefore, await CountMovementsAsync(location));
                }

                Assert.Empty(await LedgerReconciliation.FindMismatchesAsync(_fixture.ConnectionString, CancellationToken.None));
            },
            iter: Iterations,
            threads: 1);
    }

    private async Task<int> CountMovementsAsync(Guid locationId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.InventoryMovements.CountAsync(movement =>
            movement.SourceLocationId == locationId || movement.DestinationLocationId == locationId);
    }
}
