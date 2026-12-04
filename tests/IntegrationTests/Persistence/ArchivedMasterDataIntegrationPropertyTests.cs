using CsCheck;
using IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Persistence;
/// <summary>
/// Property 12 (requirements 1.13, 9.15) on real SQL Server: once a variant, a Location, or a piece is archived, every
/// new stock receipt, transfer, or sale that names it is refused with <see cref="ErrorCode.ArchivedRecord"/>. The
/// refusal leaves every balance, movement line, and sale line unchanged, and every balance still equals the replay of the
/// ledger. The use cases that decide the archive flag themselves (allocation, pack, batch completion and creation) are
/// covered by <c>ArchivedMasterDataPropertyTests</c> in the unit tests. Iterations run one at a time because the
/// reconciliation reads the whole database; each uses fresh rows.
/// </summary>
public sealed class ArchivedMasterDataIntegrationPropertyTests : IClassFixture<SqlServerDatabaseFixture>
{
    private const int Iterations = 30;
    private const int ArchivedVariant = 0;
    private const int ArchivedSource = 1;
    private const int ArchivedDestination = 2;
    private const int ArchivedPiece = 3;
    private const int Receipt = 0;
    private const int Transfer = 1;
    private const int Sale = 2;
    private readonly SqlServerDatabaseFixture _fixture;

    public ArchivedMasterDataIntegrationPropertyTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Command_AnyArchivedVariantLocationOrPiece_IsRefusedAndChangesNothingAsync()
    {
        var data = new LedgerTestData(_fixture.CreateContext);
        var flow = new SalesFlowHarness(_fixture.ConnectionString);
        await Gen.Select(Gen.Int[0, 3], Gen.Int[0, 2], Gen.Int[1, 5], Gen.Int[0, 4])
            .Where(sample => Applies(sample.Item1, sample.Item2))
            .SampleAsync(
                async sample =>
                {
                    (int scenario, int command, int quantity, int surplus) = sample;
                    bool serialized = scenario == ArchivedPiece;
                    int stock = serialized ? 1 : quantity + surplus;
                    int line = serialized ? 1 : quantity;
                    Guid source = await data.InsertLocationAsync();
                    Guid destination = await data.InsertLocationAsync();
                    Guid variant = await data.InsertVariantAsync(serialized ? TrackingMode.Serialized : TrackingMode.Quantity);
                    Guid? piece = serialized ? await data.InsertPieceAsync(variant) : null;
                    Assert.True((await flow.ReceiveAsync(source, variant, stock, piece)).IsSuccess);
                    await ArchiveAsync(scenario, variant, source, destination, piece);
                    int sourceBefore = await flow.QuantityAsync(variant, source);
                    int destinationBefore = await flow.QuantityAsync(variant, destination);
                    int linesBefore = await data.CountMovementLinesAsync(variant);

                    Result<Guid> result = command switch
                    {
                        Receipt => await flow.ReceiveAsync(scenario == ArchivedDestination ? destination : source, variant, line, scenario == ArchivedPiece ? null : piece),
                        Transfer => await flow.TransferAsync(source, destination, variant, line, piece),
                        _ => await flow.RecordSaleAsync(SalesFlowHarness.NewKey(), source, SalesFlowHarness.Line(variant, line, piece)),
                    };

                    Assert.True(result.IsFailure, $"Scenario {scenario}, command {command} was accepted.");
                    Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
                    Assert.Equal(sourceBefore, await flow.QuantityAsync(variant, source));
                    Assert.Equal(destinationBefore, await flow.QuantityAsync(variant, destination));
                    Assert.Equal(linesBefore, await data.CountMovementLinesAsync(variant));
                    await using (PenguinPlankDbContext verify = _fixture.CreateContext())
                    {
                        Assert.False(await verify.SaleLines.AnyAsync(saleLine => saleLine.VariantId == variant));
                    }

                    Assert.Empty(await LedgerReconciliation.FindMismatchesAsync(_fixture.ConnectionString, CancellationToken.None));
                },
                iter: Iterations,
                threads: 1);
    }

    // A command is refused for the archived record only when it names that record.
    private static bool Applies(int scenario, int command) =>
        scenario switch
        {
            ArchivedVariant or ArchivedSource => true,
            ArchivedDestination => command is Receipt or Transfer,
            _ => command is Transfer or Sale,
        };

    private async Task ArchiveAsync(int scenario, Guid variant, Guid source, Guid destination, Guid? piece)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        switch (scenario)
        {
            case ArchivedVariant:
                await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE [ProductVariants] SET [ActiveFlag] = 0 WHERE [Id] = {variant}");
                break;
            case ArchivedSource:
                await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Locations] SET [ActiveFlag] = 0 WHERE [Id] = {source}");
                break;
            case ArchivedDestination:
                await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Locations] SET [ActiveFlag] = 0 WHERE [Id] = {destination}");
                break;
            default:
                await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE [ProductPieces] SET [ActiveFlag] = 0 WHERE [Id] = {piece}");
                break;
        }
    }
}
