using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
namespace UnitTests.Production;

/// <summary>
/// Property 17 (requirements 3.4, 3.5, 3.7): starting a batch captures the workflow's active stages in sequence
/// order, the captured snapshot does not change when the template is edited later, and every line starts at the
/// first stage of the snapshot. Property 19 (requirements 4.1, 4.2, 4.10, 5.8) covers the snapshot-scoped stage
/// check; the append-only transition behavior is in <c>StageTransitionPropertyTests</c>.
/// </summary>
public class WorkflowSnapshotPropertyTests
{
    private const int Iterations = 1000;
    private const string Key = "key-1";
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly Guid s_workflowId = Guid.NewGuid();

    // Each stage has a retired flag, an optional flag, a wait, and a sort key. Sequence orders are the ranks of the
    // sort keys, so active stages get distinct orders 0..n-1 while the list order is unrelated to the sequence.
    private static readonly Gen<List<WorkflowStage>> s_genStages = Gen.Int[1, 8].SelectMany(count =>
        Gen.Select(
            Gen.Bool.List[count],
            Gen.Bool.List[count],
            Gen.Int[0, 72].List[count],
            Gen.Int[0, 100].List[count],
            (retired, optional, waits, keys) => BuildStages(retired, optional, waits, keys)));

    [Fact]
    public void Capture_AnyStages_ListsExactlyTheActiveStagesInSequenceOrder()
    {
        s_genStages.Sample(
            stages =>
            {
                var workflow = new ProductionWorkflow { Id = s_workflowId, Name = "Boards" };

                WorkflowSnapshot snapshot = WorkflowSnapshotPolicy.Capture(workflow, stages);

                Guid[] expected = [.. stages.Where(stage => !stage.IsRetired).OrderBy(stage => stage.SequenceOrder).Select(stage => stage.Id)];
                return snapshot.Stages.Select(stage => stage.StageId).SequenceEqual(expected)
                    && snapshot.WorkflowId == s_workflowId;
            },
            iter: Iterations);
    }

    [Fact]
    public void Capture_TemplateEditedAfterwards_SnapshotAndItsSerializedFormAreUnchanged()
    {
        Gen.Select(s_genStages, Gen.Int[0, 100]).Sample(
            sample =>
            {
                (List<WorkflowStage> stages, int editSeed) = sample;
                var workflow = new ProductionWorkflow { Id = s_workflowId, Name = "Boards" };
                WorkflowSnapshot snapshot = WorkflowSnapshotPolicy.Capture(workflow, stages);
                string serializedBefore = WorkflowSnapshotJson.Serialize(snapshot);
                WorkflowSnapshotStage[] stagesBefore = [.. snapshot.Stages];

                foreach (WorkflowStage stage in stages)
                {
                    stage.Name = $"Renamed {editSeed}";
                    stage.ExpectedWaitHours += 7;
                    stage.SequenceOrder = stage.IsRetired ? 0 : WorkflowStage.RetiredSequenceOrder;
                }

                workflow.Name = "Edited";
                return snapshot.Stages.SequenceEqual(stagesBefore)
                    && WorkflowSnapshotJson.Serialize(snapshot) == serializedBefore
                    && WorkflowSnapshotJson.Deserialize(serializedBefore).Stages.SequenceEqual(stagesBefore);
            },
            iter: Iterations);
    }

    [Fact]
    public void CaptureForBatch_AnySkipSelection_AcceptsOnlyOptionalActiveStagesAndKeepsTheRest()
    {
        Gen.Select(s_genStages, Gen.Bool.List[8], Gen.Bool).Sample(
            sample =>
            {
                (List<WorkflowStage> stages, List<bool> skipFlags, bool includeUnknownStage) = sample;
                var workflow = new ProductionWorkflow { Id = s_workflowId, Name = "Boards" };
                List<WorkflowStage> active = [.. stages.Where(stage => !stage.IsRetired).OrderBy(stage => stage.SequenceOrder)];
                List<Guid> skipped = [.. stages.Where((_, index) => skipFlags[index]).Select(stage => stage.Id)];
                if (includeUnknownStage)
                {
                    skipped.Add(Guid.NewGuid());
                }

                Result<WorkflowSnapshot> result = WorkflowSnapshotPolicy.CaptureForBatch(workflow, stages, skipped);

                HashSet<Guid> skippedIds = [.. skipped];
                bool skipsAreValid = skipped.All(id => active.Any(stage => stage.Id == id && stage.IsOptional));
                bool anyStageLeft = active.Any(stage => !skippedIds.Contains(stage.Id));
                if (!(skipsAreValid && anyStageLeft))
                {
                    return result.IsFailure && result.Error.Code == ErrorCode.Validation;
                }

                return result.IsSuccess
                    && result.Value.Stages.Select(stage => stage.StageId)
                        .SequenceEqual(active.Where(stage => !skippedIds.Contains(stage.Id)).Select(stage => stage.Id));
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateStageInSnapshot_AnyStage_AcceptsExactlyTheStagesOfTheSnapshot()
    {
        Gen.Select(s_genStages, Gen.Int[0, 8]).Sample(
            sample =>
            {
                (List<WorkflowStage> stages, int pick) = sample;
                var workflow = new ProductionWorkflow { Id = s_workflowId, Name = "Boards" };
                WorkflowSnapshot snapshot = WorkflowSnapshotPolicy.Capture(workflow, stages);
                Guid requested = pick < stages.Count ? stages[pick].Id : Guid.NewGuid();

                Result result = WorkflowSnapshotPolicy.ValidateStageInSnapshot(snapshot, requested);

                bool inSnapshot = snapshot.Stages.Any(stage => stage.StageId == requested);
                return result.IsSuccess == inSnapshot
                    && (inSnapshot || result.Error.Code == ErrorCode.Validation);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CreateAsync_AnyWorkflowStages_SnapshotsActiveStagesAndStartsEveryLineAtTheFirstAsync()
    {
        await Gen.Select(s_genStages, Gen.Int[1, 4]).SampleAsync(
            async sample =>
            {
                (List<WorkflowStage> stages, int lineCount) = sample;
                var harness = new CreateBatchUseCaseTests.Harness();
                harness.Stages.Clear();
                foreach (WorkflowStage stage in stages)
                {
                    stage.ProductionWorkflowId = harness.Workflow.Id;
                    harness.Stages.Add(stage);
                }

                BatchLineDraft[] lines = [.. Enumerable.Range(0, lineCount).Select(_ => new BatchLineDraft(harness.AddVariant(isActive: true), 2))];

                Result<Guid> result = await harness.UseCase.CreateAsync(
                    harness.ValidRequest() with { Lines = lines },
                    Key,
                    s_owner,
                    CancellationToken.None);

                List<WorkflowStage> active = [.. stages.Where(stage => !stage.IsRetired).OrderBy(stage => stage.SequenceOrder)];
                if (active.Count == 0)
                {
                    Assert.Equal(ErrorCode.Validation, result.Error.Code);
                    Assert.Empty(harness.Store.Created);
                    return;
                }

                Assert.True(result.IsSuccess);
                NewBatchRecord record = Assert.Single(harness.Store.Created);
                WorkflowSnapshot stored = WorkflowSnapshotJson.Deserialize(record.WorkflowSnapshot);
                Assert.Equal(active.Select(stage => stage.Id), stored.Stages.Select(stage => stage.StageId));
                Assert.Equal(lineCount, record.Lines.Count);
                Assert.All(record.Lines, line => Assert.Equal(active[0].Id, line.InitialStageId));
            },
            iter: Iterations);
    }

    private static List<WorkflowStage> BuildStages(List<bool> retired, List<bool> optional, List<int> waits, List<int> keys)
    {
        int[] rankByIndex = new int[keys.Count];
        int nextRank = 0;
        foreach ((int _, int index) in keys.Select((key, index) => (key, index)).OrderBy(item => item.key).ThenBy(item => item.index))
        {
            rankByIndex[index] = nextRank++;
        }

        List<WorkflowStage> stages = [];
        for (int index = 0; index < retired.Count; index++)
        {
            stages.Add(new WorkflowStage
            {
                Id = Guid.NewGuid(),
                ProductionWorkflowId = s_workflowId,
                Name = $"Stage {index}",
                SequenceOrder = retired[index] ? WorkflowStage.RetiredSequenceOrder : rankByIndex[index],
                ExpectedWaitHours = waits[index],
                IsOptional = optional[index],
            });
        }

        return stages;
    }
}
