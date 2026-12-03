using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
namespace UnitTests.Production;

/// <summary>
/// Property 19 (requirements 4.1, 4.2, 4.10, 5.8): a stage transition appends exactly one StageHistory entry that
/// records the prior stage, the new stage, the Actor and the time, stages outside the batch's snapshot are refused
/// with nothing changed, an Owner correction appends an entry, and earlier entries are never altered. Property 22
/// (requirement 4.12), at the use-case level: entries are recorded in non-decreasing time order when the clock moves
/// forward. The ordering of a read from SQL Server is checked in <c>StageHistoryOrderingPropertyTests</c>.
/// </summary>
public class StageTransitionPropertyTests
{
    private const int Iterations = 1000;
    private const string OverrideReason = "Checked by hand";
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);

    private enum StepKind
    {
        Transition,
        TransitionOutsideSnapshot,
        Correction,
        CorrectionOutsideSnapshot,
    }

    [Fact]
    public async Task TransitionAsync_AnySequenceOfSteps_AppendsHistoryOnlyForSnapshotStagesAndNeverAltersEarlierEntriesAsync()
    {
        Gen<(StepKind Kind, int Offset, int Minutes)> genStep =
            Gen.Select(Gen.Enum<StepKind>(), Gen.Int[1, 2], Gen.Int[0, 600], (kind, offset, minutes) => (kind, offset, minutes));

        await genStep.List[1, 12].SampleAsync(
            async steps =>
            {
                var harness = new BatchLineProgressUseCaseTests.Harness();
                Guid[] stages = [harness.GlueUp, harness.Cure, harness.Sand];

                foreach ((StepKind kind, int offset, int minutes) in steps)
                {
                    harness.Clock.Advance(TimeSpan.FromMinutes(minutes));
                    StageChangeRecord[] entriesBefore = [.. harness.Store.Changes];
                    Guid currentStage = harness.Store.Line.CurrentStageId!.Value;
                    Guid inSnapshotTarget = stages[(Array.IndexOf(stages, currentStage) + offset) % stages.Length];
                    bool outsideSnapshot = kind is StepKind.TransitionOutsideSnapshot or StepKind.CorrectionOutsideSnapshot;
                    Guid target = outsideSnapshot ? Guid.NewGuid() : inSnapshotTarget;

                    Result<LineProgressResult> result = kind is StepKind.Transition or StepKind.TransitionOutsideSnapshot
                        ? await harness.UseCase.TransitionAsync(
                            harness.TransitionTo(target, overrideReason: OverrideReason),
                            s_owner,
                            CancellationToken.None)
                        : await harness.UseCase.CorrectAsync(
                            harness.Correction(target, "Entered by mistake"),
                            s_owner,
                            CancellationToken.None);

                    Assert.Equal(!outsideSnapshot, result.IsSuccess);
                    Assert.True(harness.Store.Changes.Take(entriesBefore.Length).SequenceEqual(entriesBefore));
                    if (outsideSnapshot)
                    {
                        Assert.Equal(ErrorCode.Validation, result.Error.Code);
                        Assert.Equal(entriesBefore.Length, harness.Store.Changes.Count);
                        Assert.Equal(currentStage, harness.Store.Line.CurrentStageId);
                        continue;
                    }

                    Assert.Equal(entriesBefore.Length + 1, harness.Store.Changes.Count);
                    StageChangeRecord added = harness.Store.Changes[^1];
                    Assert.Equal(currentStage, added.PriorStageId);
                    Assert.Equal(target, added.NewStageId);
                    Assert.Equal(s_owner.UserId, added.ActorUserId);
                    Assert.Equal(harness.Clock.GetUtcNow(), added.OccurredAtUtc);
                    Assert.Equal(
                        kind == StepKind.Transition ? StageHistoryEntryTypes.Transition : StageHistoryEntryTypes.Correction,
                        added.EntryType);
                    Assert.Equal(target, harness.Store.Line.CurrentStageId);
                }

                Assert.Equal(
                    harness.Store.Changes.OrderBy(entry => entry.OccurredAtUtc).Select(entry => entry.HistoryId),
                    harness.Store.Changes.Select(entry => entry.HistoryId));
                Assert.Equal(harness.Store.Changes.Count, harness.Store.Changes.Select(entry => entry.HistoryId).Distinct().Count());
            },
            iter: Iterations);
    }
}
