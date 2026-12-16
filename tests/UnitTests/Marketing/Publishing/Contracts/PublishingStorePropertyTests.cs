using CsCheck;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Fakes;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>
/// **Feature: social-publishing-g2, Property 41: A stale fencing token cannot record an outcome** (store part). The
/// properties every store must keep, run through <see cref="CreateHarness"/>; the in-memory subclass runs them now and
/// the SQL Server store runs the same properties when it is added.
/// Validates: Requirements 17.13, 17.17, 17.21, 28.11, 28.12.
/// </summary>
/// <remarks>Each property runs 1000 samples.</remarks>
public abstract class PublishingStorePropertyTests
{
    /// <summary>Gets the number of samples per property; a slow store (SQL Server) may lower it.</summary>
    protected virtual int Iterations => 1000;
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    protected abstract IPublishingStoreHarness CreateHarness();

    [Fact]
    public async Task TryClaimAsync_AnyNumberOfConcurrentClaimers_ExactlyOneWinsWithTokenOneAsync()
    {
        int samples = 0;
        await Gen.Int[2, 12].SampleAsync(
            async claimers =>
            {
                Interlocked.Increment(ref samples);
                IPublishingStoreHarness harness = CreateHarness();
                (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);

                ClaimResult[] results = await Task.WhenAll(
                    Enumerable.Range(0, claimers).Select(_ => Task.Run(() => harness.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId), CancellationToken.None))));

                Assert.Single(results, result => result.IsClaimed);
                Assert.Equal(1, Assert.Single(results, result => result.IsClaimed).Claim!.FencingToken);
                Assert.Single(await harness.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
            },
            iter: Iterations);
        Assert.True(samples >= Iterations);
    }

    [Fact]
    public async Task Writes_AnyEarlierClaimAfterNewerClaims_AreLeaseLostAndChangeNothingAsync()
    {
        int samples = 0;
        await Gen.Int[1, 5].SampleAsync(
            async generations =>
            {
                Interlocked.Increment(ref samples);
                IPublishingStoreHarness harness = CreateHarness();
                (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
                var staleClaims = new List<PublishClaim>();
                PublishClaim current = await PublishingTestData.ClaimAsync(harness, job.JobId);
                for (int generation = 1; generation < generations; generation++)
                {
                    DateTimeOffset at = s_now.AddMinutes(generation * 30);
                    var retry = new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, at);
                    Assert.True((await harness.Jobs.RecordOutcomeAsync(current, retry, CancellationToken.None)).IsOk);
                    staleClaims.Add(current);
                    current = await PublishingTestData.ClaimAsync(harness, job.JobId, nowUtc: at.AddMinutes(1));
                }

                PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
                foreach (PublishClaim stale in staleClaims)
                {
                    StoreWriteResult callStart = await harness.Jobs.RecordPublishCallStartedAsync(stale, s_now.AddMinutes(1), CancellationToken.None);
                    StoreWriteResult ids = await harness.Jobs.RecordRemoteIdsAsync(stale, new RemoteIdWrite("c-1", null, null), CancellationToken.None);
                    StoreWriteResult outcome = await harness.Jobs.RecordOutcomeAsync(stale, new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now), CancellationToken.None);
                    StoreWriteResult noMatch = await harness.Jobs.RecordReconciledNoMatchAsync(stale, new ReconciledNoMatchWrite(s_now), CancellationToken.None);

                    Assert.All([callStart, ids, outcome, noMatch], result => Assert.Equal(StoreWriteStatus.LeaseLost, result.Status));
                }

                Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
                Assert.Equal(generations, before.FencingToken);
            },
            iter: Iterations);
        Assert.True(samples >= Iterations);
    }

    [Fact]
    public async Task RecordReconciledNoMatchAsync_AnyNumberOfUnknownCycles_OnlyTheFirstNoMatchIsAcceptedAsync()
    {
        int samples = 0;
        await Gen.Int[1, 4].SampleAsync(
            async cycles =>
            {
                Interlocked.Increment(ref samples);
                IPublishingStoreHarness harness = CreateHarness();
                (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
                var results = new List<StoreWriteStatus>();
                DateTimeOffset at = s_now;
                for (int cycle = 0; cycle < cycles; cycle++)
                {
                    await PublishingTestData.RunToUnknownAsync(harness, job.JobId, nowUtc: at);
                    PublishClaim reconcile = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, at.AddHours(1));
                    StoreWriteResult result = await harness.Jobs.RecordReconciledNoMatchAsync(reconcile, new ReconciledNoMatchWrite(at.AddHours(1)), CancellationToken.None);
                    results.Add(result.Status);
                    if (!result.IsOk)
                    {
                        break;
                    }

                    at = at.AddHours(2);
                }

                Assert.Equal(StoreWriteStatus.Ok, results[0]);
                Assert.All(results.Skip(1), status => Assert.Equal(StoreWriteStatus.RepeatBudgetSpent, status));
                Assert.Equal(cycles > 1 ? 2 : 1, results.Count);
                IReadOnlyList<PublishAttemptRecord> history = await harness.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None);
                Assert.Equal(1, history.Count(attempt => attempt.Outcome == AttemptOutcome.ReconciledNoMatch));
            },
            iter: Iterations);
        Assert.True(samples >= Iterations);
    }
}

/// <summary>Runs <see cref="PublishingStorePropertyTests"/> against the in-memory stores.</summary>
public sealed class InMemoryPublishingStorePropertyTests : PublishingStorePropertyTests
{
    protected override IPublishingStoreHarness CreateHarness() => new InMemoryPublishingStoreHarness();
}

/// <summary>
/// Property that only the in-memory fakes can run: it injects a failure at a random step of the composite approval write.
/// The SQL Server equivalent belongs to the integration tests of the EF stores.
/// </summary>
/// <remarks>Runs 1000 samples.</remarks>
public sealed class InMemoryPublishingFaultPropertyTests
{
    private const int Iterations = 1000;

    [Fact]
    public async Task ApproveAsync_FailureAtAnyStepOrNone_EitherCreatesEverythingOrNothingAsync()
    {
        int samples = 0;
        await Gen.Int[0, 6].SampleAsync(
            async failAtStep =>
            {
                Interlocked.Increment(ref samples);
                var harness = new InMemoryPublishingStoreHarness();
                PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
                NewApproval request = PublishingTestData.NewApproval(image);
                if (failAtStep > 0)
                {
                    harness.Faults.FailOnNthStep(failAtStep);
                }

                bool failed = false;
                try
                {
                    await harness.Approvals.ApproveAsync(request, CancellationToken.None);
                }
                catch (InjectedFailureException)
                {
                    failed = true;
                }

                ApprovalRecord? approval = await harness.Approvals.GetAsync(request.ApprovalId, CancellationToken.None);
                PublishJobRecord? job = await harness.Jobs.GetJobAsync(request.JobId, CancellationToken.None);
                PublishEvidenceRecord? evidence = await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None);
                if (failed)
                {
                    Assert.Null(approval);
                    Assert.Null(job);
                    Assert.Null(evidence);
                }
                else
                {
                    Assert.Equal(ApprovalState.Approved, approval!.State);
                    Assert.NotNull(job);
                    Assert.NotNull(evidence);
                }
            },
            iter: Iterations);
        Assert.True(samples >= Iterations);
    }
}
