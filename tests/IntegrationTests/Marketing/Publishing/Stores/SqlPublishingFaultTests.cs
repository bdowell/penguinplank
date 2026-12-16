using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using PenguinPlank.Infrastructure.Persistence;
using UnitTests.Marketing.Publishing.Contracts;
using UnitTests.Marketing.Publishing.Fakes;
using StoredMetaConnectionRow = PenguinPlank.Infrastructure.Marketing.Publishing.StoredMetaConnection;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// The SQL Server versions of the in-memory fault tests: a command that fails between the statements of a composite operation
/// must leave nothing behind, because each composite operation is one transaction. The failure is injected by a test-only
/// command interceptor; no production hook exists.
/// </summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingFaultTests(PublishingStoreDatabase database)
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    [Theory]
    [InlineData("insert")]
    [InlineData("approve")]
    public async Task ApproveAsync_FailureBeforeOrAfterTheInserts_LeavesNoApprovalJobOrEvidenceAsync(string failingStep)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup);
        NewApproval request = PublishingTestData.NewApproval(image);
        probe.FailOnce(failingStep == "insert" ? CommandProbe.InsertInto("PublishApprovals") : CommandProbe.UpdateOf("PublishApprovals"));

        await ThrowsInjectedAsync(() => faulty.Approvals.ApproveAsync(request, CancellationToken.None));

        Assert.Null(await setup.Approvals.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Null(await setup.Jobs.GetJobAsync(request.JobId, CancellationToken.None));
        Assert.Null(await setup.Evidence.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Null(await setup.Approvals.GetLiveAsync(request.DraftId, PublishingPlatform.Instagram, CancellationToken.None));
        Assert.True((await setup.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
    }

    [Fact]
    public async Task TryClaimAsync_JobUpdateFails_LeavesNoOrphanAttemptAndTheJobUnclaimedAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        probe.FailOnce(CommandProbe.UpdateOf("PublishJobs"));

        await ThrowsInjectedAsync(() => faulty.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId), CancellationToken.None));

        Assert.Empty(await setup.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
        Assert.Equal(job, await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.True((await setup.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId), CancellationToken.None)).IsClaimed);
    }

    [Fact]
    public async Task TryClaimAsync_Commands_InsertTheAttemptBeforeTheJobUpdateInOneTransactionAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness observed = database.CreateHarness(probe);
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);

        ClaimResult result = await observed.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId), CancellationToken.None);

        Assert.True(result.IsClaimed);
        IReadOnlyList<string> commands = probe.Commands;
        int lockRead = IndexOf(commands, text => text.Contains("UPDLOCK", StringComparison.Ordinal) && text.Contains("[PublishJobs]", StringComparison.Ordinal));
        int insertAttempt = IndexOf(commands, CommandProbe.InsertInto("PublishAttempts"));
        int updateJob = IndexOf(commands, CommandProbe.UpdateOf("PublishJobs"));
        Assert.True(lockRead >= 0 && lockRead < insertAttempt, "The job row is locked before anything is written.");
        Assert.True(insertAttempt >= 0 && insertAttempt < updateJob, "The attempt is inserted before the job names it as the lease holder.");
    }

    [Fact]
    public async Task RecordPublishCallStartedAsync_JobUpdateFails_LeavesTheAttemptWithoutACallStartAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim claim = await PublishingTestData.ClaimAsync(setup, job.JobId);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        probe.FailOnce(CommandProbe.UpdateOf("PublishJobs"));

        await ThrowsInjectedAsync(() => faulty.Jobs.RecordPublishCallStartedAsync(claim, s_now.AddSeconds(1), CancellationToken.None));

        Assert.Null((await setup.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.PublishCallStartedAtUtc);
        Assert.Equal(before, await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task RecordRemoteIdsAsync_JobUpdateFails_LeavesTheAttemptWithoutTheIdsAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
        probe.FailOnce(CommandProbe.UpdateOf("PublishJobs"));

        await ThrowsInjectedAsync(() => faulty.Jobs.RecordRemoteIdsAsync(claim, new RemoteIdWrite("container-1", "post-1", null), CancellationToken.None));

        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await setup.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
        Assert.Null(attempt.RemoteContainerId);
        Assert.Null(attempt.RemotePostId);
        Assert.Null((await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.RemotePostId);
    }

    [Fact]
    public async Task RecordOutcomeAsync_JobUpdateFails_LeavesTheAttemptPendingAndTheStatusUnchangedAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        probe.FailOnce(CommandProbe.UpdateOf("PublishJobs"));

        await ThrowsInjectedAsync(() => faulty.Jobs.RecordOutcomeAsync(
            claim,
            new OutcomeWrite(AttemptOutcome.TimeoutAfterSend, PublishEvent.Uncertain, s_now.AddSeconds(30), remoteIds: new RemoteIdWrite(null, "post-1", null)),
            CancellationToken.None));

        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await setup.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.Pending, attempt.Outcome);
        Assert.Null(attempt.RemotePostId);
        Assert.Equal(before, await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task RecordReconciledNoMatchAsync_JobUpdateFails_LeavesTheJobUnknownAndTheAttemptUncertainAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim original = await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
        PublishClaim reconcile = await PublishingTestData.ReconciliationClaimAsync(setup, job.JobId, s_now.AddHours(1));
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        probe.FailOnce(CommandProbe.UpdateOf("PublishJobs"));

        await ThrowsInjectedAsync(() => faulty.Jobs.RecordReconciledNoMatchAsync(reconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None));

        Assert.Equal(AttemptOutcome.TimeoutAfterSend, (await setup.Jobs.GetAttemptAsync(job.JobId, original.AttemptId, CancellationToken.None))!.Outcome);
        Assert.Equal(before, await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_AttemptUpdateFails_LeavesTheJobAndTheLeaseUntouchedAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim claim = await PublishingTestData.ClaimAsync(setup, job.JobId);
        PublishJobRecord current = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        var request = new TakeoverRequest(job.JobId, current.FencingToken, claim.AttemptId, current.Version, PublishEvent.LeaseExpiredReRunSafe, s_now.AddMinutes(11));
        probe.FailOnce(CommandProbe.UpdateOf("PublishAttempts"));

        await ThrowsInjectedAsync(() => faulty.Jobs.TryTakeOverExpiredLeaseAsync(request, CancellationToken.None));

        Assert.Equal(current, await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.Pending, (await setup.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Theory]
    [InlineData("worker", "PublishJobs")]
    [InlineData("worker", "PublishEvidence")]
    [InlineData("worker", "PublishAuditEntries")]
    [InlineData("reconciliation", "PublishJobs")]
    [InlineData("reconciliation", "PublishEvidence")]
    [InlineData("reconciliation", "PublishAuditEntries")]
    [InlineData("owner", "PublishJobs")]
    [InlineData("owner", "PublishEvidence")]
    [InlineData("owner", "PublishAuditEntries")]
    public async Task CompletePublicationAsync_FailureAtAnyLaterStatement_LeavesJobAttemptEvidenceAndAuditUnchangedAsync(string path, string failingTable)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublicationCompletion completion;
        PublishClaim claim;
        if (path == "worker")
        {
            claim = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
            completion = PublicationCompletion.ForWorkerSuccess(claim, s_now.AddSeconds(30), new RemoteIdWrite(null, "post-1", "https://example.test/p/1"), "post-1", s_now.AddSeconds(30), Guid.NewGuid());
        }
        else if (path == "reconciliation")
        {
            await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
            claim = await PublishingTestData.ReconciliationClaimAsync(setup, job.JobId, s_now.AddHours(1));
            completion = PublicationCompletion.ForReconciliationMatch(claim, s_now.AddHours(1), new RemoteIdWrite(null, "post-1", null), "post-1", s_now.AddSeconds(3), Guid.NewGuid());
        }
        else
        {
            claim = await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
            PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
            completion = PublicationCompletion.ForOwnerConfirmed(job.JobId, unknown.Version, s_now.AddHours(5), Guid.NewGuid(), Guid.NewGuid(), "https://example.test/p/1", "post-1", s_now.AddSeconds(3));
        }

        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        PublishAttemptRecord attemptBefore = Assert.IsType<PublishAttemptRecord>(await setup.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
        probe.FailOnce(failingTable == "PublishAuditEntries" ? CommandProbe.InsertInto(failingTable) : CommandProbe.UpdateOf(failingTable));

        await ThrowsInjectedAsync(() => faulty.Jobs.CompletePublicationAsync(completion, CancellationToken.None));

        Assert.Equal(before, await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(attemptBefore, await setup.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
        Assert.Null((await setup.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.RemotePublicationId);
        Assert.Empty(await setup.Audit.ListForJobAsync(job.JobId, CancellationToken.None));
        Assert.True((await setup.Jobs.CompletePublicationAsync(completion, CancellationToken.None)).IsOk);
    }

    [Theory]
    [InlineData("withdraw")]
    [InlineData("invalidate")]
    public async Task WithdrawOrInvalidate_ApprovalUpdateFails_LeavesTheJobUnchangedAsync(string operation)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        probe.FailOnce(CommandProbe.UpdateOf("PublishApprovals"));

        Task<ApprovalChangeResult> change = operation == "withdraw"
            ? faulty.Approvals.WithdrawAsync(request.ApprovalId, s_now, CancellationToken.None)
            : faulty.Approvals.InvalidateAsync(request.ApprovalId, InvalidationTrigger.CaptionEdited, s_now, CancellationToken.None);
        await ThrowsInjectedAsync(() => change);

        Assert.Equal(job, await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(ApprovalState.Approved, (await setup.Approvals.GetAsync(request.ApprovalId, CancellationToken.None))!.State);
    }

    [Fact]
    public async Task TryPurgeAsync_CommitStepFailsAfterTheBytesAreDeleted_KeepsTheRecordUnpurgedAndMarkPurgedRecoversAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup);
        var purge = new PurgeRequest(image.Id, s_now, TimeSpan.FromDays(30));
        probe.FailOnce(CommandProbe.UpdateOf("PreparedImages"));

        await ThrowsInjectedAsync(() => faulty.Purge.TryPurgeAsync(purge, token => setup.Images.DeleteContentAsync(image.Id, token), CancellationToken.None));

        PreparedImageRecord stored = Assert.IsType<PreparedImageRecord>(await setup.Images.GetAsync(image.Id, CancellationToken.None));
        Assert.False(stored.IsPurged);
        Assert.True((await setup.Images.OpenReadAsync(image.Id, CancellationToken.None)).IsFailure);
        PurgeResult recovered = await setup.Purge.MarkPurgedAsync(purge, PurgeMarkMode.PolicyChecked, CancellationToken.None);
        Assert.Equal(PurgeOutcome.Purged, recovered.Outcome);
        Assert.True((await setup.Images.GetAsync(image.Id, CancellationToken.None))!.IsPurged);
    }

    [Fact]
    public async Task SaveCurrentAsync_InsertFails_KeepsThePreviousConnectionCurrentWithItsCiphertextAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness faulty = database.CreateHarness(probe);
        NewMetaConnection first = Connection(FakeCiphertext(1));
        await setup.Connections.SaveCurrentAsync(first, s_now, CancellationToken.None);
        probe.FailOnce(CommandProbe.InsertInto("MetaConnections"));

        await ThrowsInjectedAsync(() => faulty.Connections.SaveCurrentAsync(Connection(FakeCiphertext(2)), s_now.AddMinutes(1), CancellationToken.None));

        MetaConnectionView current = Assert.IsType<MetaConnectionView>(await setup.Connections.GetCurrentAsync(CancellationToken.None));
        Assert.Equal(first.ConnectionId, current.ConnectionId);
        Assert.True(current.HasUserToken);
        Assert.Equal(FakeCiphertext(1).ToArray(), (await setup.Connections.GetTokenCiphertextAsync(first.ConnectionId, MetaTokenKind.User, CancellationToken.None))!.ToArray());
    }

    [Fact]
    public async Task SetStateAsync_BothPlatformsNotConnected_ClearsTheCiphertextInTheSameUpdateStatementAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness observed = database.CreateHarness(probe);
        NewMetaConnection connection = Connection(FakeCiphertext(3)) with { PageToken = FakeCiphertext(4) };
        await setup.Connections.SaveCurrentAsync(connection, s_now, CancellationToken.None);
        Assert.True((await setup.Connections.SetStateAsync(connection.ConnectionId, PublishingPlatform.Facebook, ConnectionState.NotConnected, s_now, CancellationToken.None)).IsOk);
        probe.Clear();

        StoreWriteResult result = await observed.Connections.SetStateAsync(connection.ConnectionId, PublishingPlatform.Instagram, ConnectionState.NotConnected, s_now.AddMinutes(1), CancellationToken.None);

        Assert.True(result.IsOk);
        string update = probe.Commands.Single(CommandProbe.UpdateOf("MetaConnections"));
        Assert.Contains("[UserTokenCiphertext]", update, StringComparison.Ordinal);
        Assert.Contains("[PageTokenCiphertext]", update, StringComparison.Ordinal);
        await using PenguinPlankDbContext db = database.CreateContext();
        StoredMetaConnectionRow row = await db.Set<StoredMetaConnectionRow>().AsNoTracking().SingleAsync(item => item.Id == connection.ConnectionId);
        Assert.Null(row.UserTokenCiphertext);
        Assert.Null(row.PageTokenCiphertext);
    }

    // EF wraps an exception thrown while it saves changes in a DbUpdateException, so the injected failure is looked for in the chain.
    private static async Task ThrowsInjectedAsync(Func<Task> action)
    {
        Exception thrown = await Assert.ThrowsAnyAsync<Exception>(action);
        var chain = new List<Exception>();
        for (Exception? current = thrown; current is not null; current = current.InnerException)
        {
            chain.Add(current);
        }

        Assert.Contains(chain, exception => exception is InjectedFailureException);
    }

    private static int IndexOf(IReadOnlyList<string> commands, Func<string, bool> predicate)
    {
        for (int index = 0; index < commands.Count; index++)
        {
            if (predicate(commands[index]))
            {
                return index;
            }
        }

        return -1;
    }

    // Fake ciphertext only: opaque bytes, never a real credential and never produced by a vault.
    private static ProtectedToken FakeCiphertext(byte seed) => new([seed, 0xCA, 0xFE, 0xBA, 0xBE, (byte)(seed + 1), 0x01, 0x02]);

    private static NewMetaConnection Connection(ProtectedToken userToken) =>
        new(
            Guid.NewGuid(),
            MetaRoute.FacebookLogin,
            ConnectionState.Active,
            ConnectionState.Active,
            ["pages_manage_posts", "instagram_content_publish"],
            "long-lived",
            s_now,
            s_now.AddDays(60),
            null,
            userToken,
            null,
            "ABCD",
            "fake-page-100",
            "fake-ig-200");
}
