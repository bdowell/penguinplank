using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Contracts;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// Concurrent approval creation for one draft and platform from independent contexts and connections, coordinated with a barrier
/// placed just before the approval insert (no sleeps), plus the approval lifecycle invariant (an Approved approval always has its
/// job and evidence) checked through the stores and through direct SQL.
/// </summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingApprovalConcurrencyTests(PublishingStoreDatabase database)
{
    private const int LifecycleViolation = 50013;
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public async Task ApproveAsync_ContextsReleasedTogetherForTheSameDraftAndPlatform_ExactlyOneWinsAndTheRestGetATypedResultAsync(int contenders)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var raw = new PublishingDb(database.ConnectionString);
        Guid draftId = await raw.InsertDraftAsync();
        var barrier = new AsyncBarrier(contenders);
        var requests = new List<NewApproval>();
        var races = new List<Task<ApproveResult>>();
        for (int index = 0; index < contenders; index++)
        {
            // A different image per contender: the image row lock then does not serialise them, so the unique live-approval index decides.
            PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup, seed: index + 1);
            NewApproval request = PublishingTestData.NewApproval(image, draftId: draftId);
            requests.Add(request);
            var probe = new CommandProbe();
            probe.RunBefore(CommandProbe.InsertInto("PublishApprovals"), barrier.SignalAndWaitAsync);
            var stores = new StoreSet(database.CreateFactory(probe));
            races.Add(Task.Run(() => stores.Approvals.ApproveAsync(request, CancellationToken.None)));
        }

        ApproveResult[] results = await Task.WhenAll(races);

        ApproveResult winner = Assert.Single(results, result => result.IsApproved);
        Assert.All(results.Where(result => !result.IsApproved), result => Assert.Equal(ApproveOutcome.LiveApprovalExists, result.Outcome));
        IReadOnlyList<ApprovalRecord> stored = await setup.Approvals.ListByDraftAsync(draftId, CancellationToken.None);
        ApprovalRecord only = Assert.Single(stored);
        Assert.Equal(winner.Approval!.ApprovalId, only.ApprovalId);
        Assert.Equal(ApprovalState.Approved, only.State);
        Assert.Equal(1, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [PublishJobs] j JOIN [PublishApprovals] a ON a.[Id] = j.[ApprovalId] WHERE a.[DraftId] = @draft", new SqlParameter("@draft", draftId)));
        Assert.Equal(1, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [PublishEvidence] e JOIN [PublishApprovals] a ON a.[Id] = e.[ApprovalId] WHERE a.[DraftId] = @draft", new SqlParameter("@draft", draftId)));
        foreach (NewApproval loser in requests.Where(request => request.ApprovalId != only.ApprovalId))
        {
            Assert.Null(await setup.Approvals.GetAsync(loser.ApprovalId, CancellationToken.None));
            Assert.Null(await setup.Jobs.GetJobAsync(loser.JobId, CancellationToken.None));
        }
    }

    [Fact]
    public async Task ApproveAsync_SameApprovalIdFromIndependentContexts_ExactlyOneCreatesItAndTheRestAreDuplicatesAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup);
        Guid draftId = await new PublishingDb(database.ConnectionString).InsertDraftAsync();
        NewApproval request = PublishingTestData.NewApproval(image, draftId: draftId);
        var barrier = new AsyncBarrier(4);

        ApproveResult[] results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ =>
            {
                var probe = new CommandProbe();
                probe.RunBefore(CommandProbe.LockRead("PreparedImages"), barrier.SignalAndWaitAsync);
                var stores = new StoreSet(database.CreateFactory(probe));
                return Task.Run(() => stores.Approvals.ApproveAsync(request, CancellationToken.None));
            }));

        Assert.Single(results, result => result.IsApproved);
        Assert.All(results.Where(result => !result.IsApproved), result => Assert.True(result.Outcome is ApproveOutcome.DuplicateId or ApproveOutcome.LiveApprovalExists));
        Assert.Single(await setup.Approvals.ListByDraftAsync(draftId, CancellationToken.None));
    }

    [Fact]
    public async Task ApprovedApproval_AfterStoreOperationsAndInjectedFailures_AlwaysHasAJobAndEvidenceAsync()
    {
        SqlPublishingStoreHarness harness = database.CreateFreshHarness();
        string connectionString = harness.Factory.CreateDbContext().Database.GetConnectionString()!;
        var raw = new PublishingDb(connectionString);
        var factoryStores = new StoreSet(harness.Factory);

        // Successful approvals, a withdrawal and an invalidation.
        (NewApproval kept, _) = await PublishingTestData.CreateJobAsync(harness, imageSeed: 1);
        (NewApproval withdrawn, _) = await PublishingTestData.CreateJobAsync(harness, imageSeed: 2);
        (NewApproval invalidated, _) = await PublishingTestData.CreateJobAsync(harness, imageSeed: 3);
        Assert.True((await harness.Approvals.WithdrawAsync(withdrawn.ApprovalId, s_now, CancellationToken.None)).IsChanged);
        Assert.True((await harness.Approvals.InvalidateAsync(invalidated.ApprovalId, InvalidationTrigger.CaptionEdited, s_now, CancellationToken.None)).IsChanged);

        // Approvals that fail at each of the first commands: nothing of them may remain.
        for (int ordinal = 1; ordinal <= 8; ordinal++)
        {
            PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness, seed: 10 + ordinal);
            Guid draftId = await raw.InsertDraftAsync();
            NewApproval request = PublishingTestData.NewApproval(image, draftId: draftId);
            var probe = new CommandProbe();
            probe.FailNthCommand(ordinal);
            var faulty = new StoreSet(new TestContextFactory(connectionString, probe));
            try
            {
                await faulty.Approvals.ApproveAsync(request, CancellationToken.None);
            }
            catch (Exception exception)
            {
                Assert.True(StoreAssert.IsInjected(exception));
                Assert.Null(await harness.Approvals.GetAsync(request.ApprovalId, CancellationToken.None));
            }
        }

        Assert.Equal(0, await raw.ScalarAsync<int>(ApprovedWithoutJobOrEvidenceSql));
        Assert.True((await factoryStores.Approvals.GetAsync(kept.ApprovalId, CancellationToken.None))!.State == ApprovalState.Approved);

        // The same invariant through direct SQL: Pending to Approved without a job or evidence, and removal of the job or evidence of an Approved approval.
        (Guid pendingId, _, _) = await raw.InsertPendingApprovalAsync("Instagram");
        await raw.ExpectErrorAsync(
            LifecycleViolation,
            "UPDATE [PublishApprovals] SET [State] = 'Approved', [ApprovedAtUtc] = @at, [StateChangedAtUtc] = @at, [UpdatedAtUtc] = @at WHERE [Id] = @id",
            new SqlParameter("@at", PublishingDb.Now),
            new SqlParameter("@id", pendingId));
        await Assert.ThrowsAsync<SqlException>(() => raw.ExecuteAsync("DELETE FROM [PublishJobs] WHERE [ApprovalId] = @id", new SqlParameter("@id", kept.ApprovalId)));
        await Assert.ThrowsAsync<SqlException>(() => raw.ExecuteAsync("DELETE FROM [PublishEvidence] WHERE [ApprovalId] = @id", new SqlParameter("@id", kept.ApprovalId)));
        Assert.Equal(0, await raw.ScalarAsync<int>(ApprovedWithoutJobOrEvidenceSql));
    }

    private const string ApprovedWithoutJobOrEvidenceSql =
        "SELECT COUNT(*) FROM [PublishApprovals] a WHERE a.[State] = 'Approved' AND (NOT EXISTS (SELECT 1 FROM [PublishJobs] j WHERE j.[ApprovalId] = a.[Id]) OR NOT EXISTS (SELECT 1 FROM [PublishEvidence] e WHERE e.[ApprovalId] = a.[Id]))";
}
