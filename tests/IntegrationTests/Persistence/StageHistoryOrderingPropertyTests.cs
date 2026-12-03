using CsCheck;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Production;
namespace IntegrationTests.Persistence;

/// <summary>
/// Property 22 (requirement 4.12): the StageHistory of a line reads back in chronological order whatever order the
/// rows were written in, including rows that share an instant. The order is decided by the SQL query in
/// <see cref="EfProductionBatchReader"/>, so the property runs against real SQL Server and the actual migrations.
/// Each iteration seeds its own workflow, batch and line, so iterations cannot see each other's rows.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class StageHistoryOrderingPropertyTests
{
    private const int Iterations = 30;
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);
    private static readonly DateTimeOffset s_start = new(2030, 3, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly SqlServerDatabaseFixture _fixture;

    public StageHistoryOrderingPropertyTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task GetStageHistoryAsync_EntriesWrittenInAnyOrder_ReadBackChronologicallyAndStablyAsync()
    {
        await Gen.Int[0, 6].List[1, 10].SampleAsync(
            async minuteOffsets =>
            {
                (Guid batchId, Guid lineId, Guid stageId) = await SeedLineAsync();
                Guid[] ids = [.. minuteOffsets.Select(_ => Guid.NewGuid())];
                await using (PenguinPlankDbContext context = _fixture.CreateContext())
                {
                    for (int index = 0; index < ids.Length; index++)
                    {
                        context.StageHistories.Add(new StageHistory
                        {
                            Id = ids[index],
                            ProductionBatchLineId = lineId,
                            WorkflowStageId = stageId,
                            ActorUserId = Guid.NewGuid(),
                            EnteredAtUtc = s_start.AddMinutes(minuteOffsets[index]),
                            EntryType = index % 2 == 0 ? StageHistoryEntryTypes.Transition : StageHistoryEntryTypes.Correction,
                        });
                    }

                    await context.SaveChangesAsync();
                }

                IReadOnlyList<StageHistoryEntryView> first = (await ReadAsync(batchId, lineId))!;
                IReadOnlyList<StageHistoryEntryView> second = (await ReadAsync(batchId, lineId))!;

                Assert.Equal(ids.Order(), first.Select(entry => entry.HistoryId).Order());
                Assert.Equal(first.OrderBy(entry => entry.EnteredAtUtc).Select(entry => entry.EnteredAtUtc), first.Select(entry => entry.EnteredAtUtc));
                Assert.Equal(first.Select(entry => entry.HistoryId), second.Select(entry => entry.HistoryId));
            },
            iter: Iterations);
    }

    private async Task<IReadOnlyList<StageHistoryEntryView>?> ReadAsync(Guid batchId, Guid lineId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await new EfProductionBatchReader(context, s_zone).GetStageHistoryAsync(batchId, lineId, CancellationToken.None);
    }

    private async Task<(Guid BatchId, Guid LineId, Guid StageId)> SeedLineAsync()
    {
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        var stage = new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 };
        var batch = new ProductionBatch
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            VariantId = Guid.NewGuid(),
            PlannedQuantity = 10,
            Priority = 1,
            Status = BatchCreationPolicy.InitialBatchStatus,
            TargetDate = LocalDateConverter.ToStoredValue(new DateOnly(2030, 4, 1), s_zone),
        };
        var line = new ProductionBatchLine
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batch.Id,
            VariantId = batch.VariantId,
            PlannedQuantity = 10,
            CurrentStageId = stage.Id,
            Disposition = BatchCreationPolicy.InitialLineDisposition,
        };
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.Add(stage);
        context.ProductionBatches.Add(batch);
        await context.SaveChangesAsync();
        context.ProductionBatchLines.Add(line);
        await context.SaveChangesAsync();
        return (batch.Id, line.Id, stage.Id);
    }
}
