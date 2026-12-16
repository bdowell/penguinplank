using CsCheck;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>
/// **Feature: social-publishing-g2, Property 42: An uncertain outcome never returns the job to a state that publishes
/// again.** Any sequence of outcome writes, with any outcome and event that an <see cref="OutcomeWrite"/> accepts, leaves
/// a job whose publish call was sent and whose outcome is uncertain in
/// <see cref="PublishStatus.PublishingOutcomeUnknown"/> or <see cref="PublishStatus.Published"/> (through
/// reconciliation). Only <see cref="IPublishJobStore.RecordReconciledNoMatchAsync"/> moves it back to Scheduled. The
/// in-memory subclass runs this now; the SQL Server store runs the same property when it is added.
/// Validates: Requirements 17.4, 17.6, 17.13, 17.22.
/// </summary>
/// <remarks>Runs 1000 samples.</remarks>
public abstract class PublishOutcomePairingPropertyTests
{
    /// <summary>Gets the number of samples per property; a slow store (SQL Server) may lower it.</summary>
    protected virtual int Iterations => 1000;
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    private static readonly (AttemptOutcome Outcome, PublishEvent StatusEvent)[] s_constructablePairs =
    [
        .. Enum.GetValues<AttemptOutcome>()
            .SelectMany(outcome => Enum.GetValues<PublishEvent>().Select(statusEvent => (outcome, statusEvent)))
            .Where(pair => pair.outcome != AttemptOutcome.Pending && OutcomeEventPairing.IsPossible(pair.outcome, pair.statusEvent, hasRemotePostId: false)),
    ];

    protected abstract IPublishingStoreHarness CreateHarness();

    [Fact]
    public async Task RecordOutcomeAsync_AnyWriteSequenceAfterAnUncertainSentCall_NeverReturnsTheJobToAPublishingStateAsync()
    {
        int samples = 0;
        Gen<(int PairIndex, bool WithPostId)> write = Gen.Int[0, s_constructablePairs.Length - 1].Select(Gen.Bool);
        await write.List[1, 6].SampleAsync(
            async writes =>
            {
                Interlocked.Increment(ref samples);
                IPublishingStoreHarness harness = CreateHarness();
                (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
                PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
                bool reachedUnknown = false;

                for (int index = 0; index < writes.Count; index++)
                {
                    (AttemptOutcome outcome, PublishEvent statusEvent) = s_constructablePairs[writes[index].PairIndex];
                    RemoteIdWrite? remoteIds = writes[index].WithPostId || statusEvent == PublishEvent.RemoteIdConfirmed
                        ? new RemoteIdWrite(null, "post-1", null)
                        : null;
                    OutcomeWrite outcomeWrite;
                    try
                    {
                        outcomeWrite = new OutcomeWrite(outcome, statusEvent, s_now.AddMinutes(index + 1), HoldReason.PublishingDisabled, remoteIds: remoteIds);
                    }
                    catch (ArgumentException)
                    {
                        continue;
                    }

                    await harness.Jobs.RecordOutcomeAsync(claim, outcomeWrite, CancellationToken.None);

                    PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
                    PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
                    reachedUnknown |= OutcomeEventPairing.IsUncertain(attempt.Outcome);
                    if (OutcomeEventPairing.IsUncertain(attempt.Outcome))
                    {
                        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, stored.Status);
                    }

                    if (reachedUnknown)
                    {
                        Assert.DoesNotContain(stored.Status, new[] { PublishStatus.Scheduled, PublishStatus.Preparing, PublishStatus.Publishing });
                        Assert.True(stored.Status is PublishStatus.PublishingOutcomeUnknown or PublishStatus.Published);
                    }
                }
            },
            iter: Iterations);
        Assert.True(samples >= Iterations);
    }

    [Fact]
    public async Task RecordOutcomeAsync_AnyUncertainOutcomeWithAnyEvent_NeverLeavesPublishingForAPublishingStateAsync()
    {
        int samples = 0;
        Gen<(int OutcomeIndex, int EventIndex)> attack = Gen.Int[0, 2].Select(Gen.Int[0, Enum.GetValues<PublishEvent>().Length - 1]);
        AttemptOutcome[] uncertain = [AttemptOutcome.TimeoutAfterSend, AttemptOutcome.ConnectionLostAfterSend, AttemptOutcome.OutcomeUnknown];
        PublishEvent[] events = Enum.GetValues<PublishEvent>();
        await attack.SampleAsync(
            async pick =>
            {
                Interlocked.Increment(ref samples);
                IPublishingStoreHarness harness = CreateHarness();
                (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
                PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
                AttemptOutcome outcome = uncertain[pick.OutcomeIndex];
                PublishEvent statusEvent = events[pick.EventIndex];

                bool constructed = true;
                try
                {
                    var write = new OutcomeWrite(outcome, statusEvent, s_now.AddMinutes(1), HoldReason.PublishingDisabled);
                    StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(claim, write, CancellationToken.None);
                    Assert.Equal(statusEvent == PublishEvent.Uncertain, result.IsOk);
                }
                catch (ArgumentException)
                {
                    constructed = false;
                    Assert.NotEqual(PublishEvent.Uncertain, statusEvent);
                }

                PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
                Assert.Equal(constructed && statusEvent == PublishEvent.Uncertain ? PublishStatus.PublishingOutcomeUnknown : PublishStatus.Publishing, stored.Status);
            },
            iter: Iterations);
        Assert.True(samples >= Iterations);
    }
}
