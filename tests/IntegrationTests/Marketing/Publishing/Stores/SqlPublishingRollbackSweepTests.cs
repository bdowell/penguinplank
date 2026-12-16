using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Contracts;
using Xunit.Abstractions;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// Fault injection at EVERY command of every composite store operation. For each operation the test arranges a fresh state,
/// then runs the operation once per command ordinal N = 1, 2, ... with the Nth command failing; each failed run must leave every
/// row the operation may touch (all columns and row versions) exactly as before. The sweep ends at the first N the operation
/// completes without reaching, and that last run must succeed and change something. Real SQL Server, real migrations, an isolated database.
/// </summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingRollbackSweepTests(PublishingStoreDatabase database, ITestOutputHelper output)
{
    private const int MaximumCommands = 80;
    private const int MinimumInjectionPoints = 2;
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    public static TheoryData<string> Operations => new()
    {
        "Approve",
        "Claim",
        "ClaimForReconciliation",
        "TakeoverReRunSafe",
        "TakeoverOutcomeUnknown",
        "CallStarted",
        "RemoteIds",
        "OutcomeUncertain",
        "OutcomeRetry",
        "NoMatch",
        "CompleteWorker",
        "CompleteReconciliation",
        "CompleteOwner",
        "Withdraw",
        "Invalidate",
        "OwnerEvent",
        "Purge",
        "MarkPurged",
        "MarkPurgedBytesMissing",
        "SaveConnection",
        "DisconnectBothPlatforms",
        "ClearTokens",
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task Operation_FailureAtEachCommand_RollsBackEverythingAndTheOperationThenSucceedsAsync(string operation)
    {
        int injectionPoints = 0;
        for (int ordinal = 1; ordinal <= MaximumCommands; ordinal++)
        {
            SqlPublishingStoreHarness setup = database.CreateHarness();
            Scenario scenario = await ArrangeAsync(operation, setup);
            var probe = new CommandProbe();
            var stores = new StoreSet(database.CreateFactory(probe));
            string before = await StoreSnapshot.TakeAsync(database.ConnectionString, scenario.Keys);
            probe.FailNthCommand(ordinal);

            bool threw = false;
            bool succeeded = false;
            try
            {
                succeeded = await scenario.RunAsync(stores);
            }
            catch (Exception exception)
            {
                threw = true;
                Assert.True(StoreAssert.IsInjected(exception), $"{operation}, command {ordinal}: unexpected exception {exception}");
            }

            string after = await StoreSnapshot.TakeAsync(database.ConnectionString, scenario.Keys);
            Assert.Equal(threw, probe.InjectedFailureFired);
            if (threw)
            {
                Assert.Equal(before, after);
                injectionPoints++;
                continue;
            }

            Assert.True(succeeded, $"{operation}: the run that reached no injected failure did not succeed.");
            Assert.NotEqual(before, after);
            Assert.True(injectionPoints >= MinimumInjectionPoints, $"{operation}: only {injectionPoints} command(s) were exercised.");
            output.WriteLine($"{operation}: {injectionPoints} command(s) failed one at a time; each rolled back completely; the next run succeeded.");
            return;
        }

        Assert.Fail($"{operation}: more than {MaximumCommands} commands.");
    }

    [Theory]
    [InlineData("PublishApprovals", "INSERT", "the Pending approval insert")]
    [InlineData("PublishJobs", "INSERT", "the job insert")]
    [InlineData("PublishEvidence", "INSERT", "the evidence insert")]
    [InlineData("PublishApprovals", "UPDATE", "the move to Approved")]
    public async Task ApproveAsync_DatabaseFailsAtEachStepOfTheSequence_LeavesNoApprovalJobOrEvidenceAsync(string table, string operation, string step)
    {
        SqlPublishingStoreHarness harness = database.CreateFreshHarness();
        string connectionString = harness.Factory.CreateDbContext().Database.GetConnectionString()!;
        var raw = new PublishingDb(connectionString);
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        Guid draftId = await raw.InsertDraftAsync();
        NewApproval request = PublishingTestData.NewApproval(image, draftId: draftId);
        var keys = new SnapshotKeys(request.ApprovalId, request.JobId, image.Id);
        string before = await StoreSnapshot.TakeAsync(connectionString, keys);
        await raw.ExecuteAsync($"CREATE TRIGGER [TR_TestFailure] ON [{table}] AFTER {operation} AS THROW 59999, N'injected failure', 1;");
        var stores = new StoreSet(harness.Factory);

        Exception thrown = await Assert.ThrowsAnyAsync<Exception>(() => stores.Approvals.ApproveAsync(request, CancellationToken.None));

        Assert.True(StoreAssert.IsInjected(thrown, 59999), $"Failure at {step} was not the injected one: {thrown}");
        Assert.Equal(before, await StoreSnapshot.TakeAsync(connectionString, keys));
        Assert.Equal(0, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [PublishApprovals]"));
        Assert.Equal(0, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [PublishJobs]"));
        Assert.Equal(0, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [PublishEvidence]"));
        await raw.ExecuteAsync("DROP TRIGGER [TR_TestFailure]");
        Assert.True((await stores.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
    }

    private async Task<Scenario> ArrangeAsync(string operation, SqlPublishingStoreHarness setup)
    {
        switch (operation)
        {
            case "Approve":
                {
                    PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup);
                    Guid draftId = await new PublishingDb(database.ConnectionString).InsertDraftAsync();
                    NewApproval request = PublishingTestData.NewApproval(image, draftId: draftId);
                    return new Scenario(
                        new SnapshotKeys(request.ApprovalId, request.JobId, image.Id),
                        async stores => (await stores.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
                }

            case "Claim":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId), CancellationToken.None)).IsClaimed);
                }

            case "ClaimForReconciliation":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.TryClaimForReconciliationAsync(new ReconciliationClaimRequest(job.JobId, s_now.AddHours(1), PublishingTestData.Lease), CancellationToken.None)).IsClaimed);
                }

            case "TakeoverReRunSafe":
            case "TakeoverOutcomeUnknown":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    PublishClaim claim = operation == "TakeoverReRunSafe"
                        ? await PublishingTestData.ClaimAsync(setup, job.JobId)
                        : await PublishingTestData.StartPublishingAsync(setup, job.JobId);
                    PublishJobRecord current = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
                    PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await setup.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
                    DateTimeOffset later = s_now.AddMinutes(11);
                    PublishEvent takeoverEvent = AttemptTakeoverPolicy.ToEvent(AttemptTakeoverPolicy.Decide(attempt, current.LeaseExpiresAtUtc!.Value, later))!.Value;
                    var takeover = new TakeoverRequest(job.JobId, current.FencingToken, claim.AttemptId, current.Version, takeoverEvent, later);
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.TryTakeOverExpiredLeaseAsync(takeover, CancellationToken.None)).IsTakenOver);
                }

            case "CallStarted":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    PublishClaim claim = await PublishingTestData.ClaimAsync(setup, job.JobId);
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.RecordPublishCallStartedAsync(claim, s_now.AddSeconds(1), CancellationToken.None)).IsOk);
                }

            case "RemoteIds":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    PublishClaim claim = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.RecordRemoteIdsAsync(claim, new RemoteIdWrite("container-1", "post-1", null), CancellationToken.None)).IsOk);
                }

            case "OutcomeUncertain":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    PublishClaim claim = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
                    var write = new OutcomeWrite(AttemptOutcome.TimeoutAfterSend, PublishEvent.Uncertain, s_now.AddSeconds(30), remoteIds: new RemoteIdWrite(null, "post-1", null));
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.RecordOutcomeAsync(claim, write, CancellationToken.None)).IsOk);
                }

            case "OutcomeRetry":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    PublishClaim claim = await PublishingTestData.ClaimAsync(setup, job.JobId);
                    var write = new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now.AddMinutes(1));
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.RecordOutcomeAsync(claim, write, CancellationToken.None)).IsOk);
                }

            case "NoMatch":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
                    PublishClaim reconcile = await PublishingTestData.ReconciliationClaimAsync(setup, job.JobId, s_now.AddHours(1));
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.RecordReconciledNoMatchAsync(reconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None)).IsOk);
                }

            case "CompleteWorker":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    PublishClaim claim = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
                    PublicationCompletion completion = PublicationCompletion.ForWorkerSuccess(claim, s_now.AddSeconds(30), new RemoteIdWrite(null, "post-1", "https://example.test/p/1"), "post-1", s_now.AddSeconds(30), Guid.NewGuid());
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.CompletePublicationAsync(completion, CancellationToken.None)).IsOk);
                }

            case "CompleteReconciliation":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
                    PublishClaim reconcile = await PublishingTestData.ReconciliationClaimAsync(setup, job.JobId, s_now.AddHours(1));
                    PublicationCompletion completion = PublicationCompletion.ForReconciliationMatch(reconcile, s_now.AddHours(1), new RemoteIdWrite(null, "post-1", null), "post-1", s_now.AddSeconds(3), Guid.NewGuid());
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.CompletePublicationAsync(completion, CancellationToken.None)).IsOk);
                }

            case "CompleteOwner":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
                    PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
                    PublicationCompletion completion = PublicationCompletion.ForOwnerConfirmed(job.JobId, unknown.Version, s_now.AddHours(5), Guid.NewGuid(), Guid.NewGuid(), "https://example.test/p/1", "post-1", s_now.AddSeconds(3));
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.CompletePublicationAsync(completion, CancellationToken.None)).IsOk);
                }

            case "Withdraw":
            case "Invalidate":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (operation == "Withdraw"
                            ? await stores.Approvals.WithdrawAsync(request.ApprovalId, s_now, CancellationToken.None)
                            : await stores.Approvals.InvalidateAsync(request.ApprovalId, InvalidationTrigger.CaptionEdited, s_now, CancellationToken.None)).IsChanged);
                }

            case "OwnerEvent":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Jobs.ApplyOwnerEventAsync(new OwnerStatusChange(job.JobId, PublishEvent.Cancel, job.Version, s_now), CancellationToken.None)).IsOk);
                }

            case "Purge":
            case "MarkPurged":
                {
                    PreparedImageRecord image = await PublishingTestData.SaveImageAsync(setup);
                    var purge = new PurgeRequest(image.Id, s_now, TimeSpan.FromDays(30));
                    return new Scenario(
                        new SnapshotKeys(Guid.Empty, Guid.Empty, image.Id),
                        async stores => (operation == "Purge"
                            ? await stores.Purge.TryPurgeAsync(purge, token => setup.Images.DeleteContentAsync(image.Id, token), CancellationToken.None)
                            : await stores.Purge.MarkPurgedAsync(purge, PurgeMarkMode.PolicyChecked, CancellationToken.None)).Outcome == PurgeOutcome.Purged);
                }

            case "MarkPurgedBytesMissing":
                {
                    (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
                    var recovery = new PurgeRequest(request.Snapshot.Content.PreparedImage.Id, s_now, TimeSpan.FromDays(30), Guid.NewGuid());
                    return new Scenario(
                        KeysOf(request, job),
                        async stores => (await stores.Purge.MarkPurgedAsync(recovery, PurgeMarkMode.BytesConfirmedMissing, CancellationToken.None)).Outcome == PurgeOutcome.Purged);
                }

            case "SaveConnection":
                {
                    NewMetaConnection first = ConnectionTestData.Connection(ConnectionTestData.FakeCiphertext(1));
                    await setup.Connections.SaveCurrentAsync(first, s_now, CancellationToken.None);
                    NewMetaConnection second = ConnectionTestData.Connection(ConnectionTestData.FakeCiphertext(2));
                    return new Scenario(
                        new SnapshotKeys(Guid.Empty, Guid.Empty, Guid.Empty, first.ConnectionId, second.ConnectionId),
                        async stores => (await stores.Connections.SaveCurrentAsync(second, s_now.AddMinutes(1), CancellationToken.None)).ConnectionId == second.ConnectionId);
                }

            case "DisconnectBothPlatforms":
            case "ClearTokens":
                {
                    NewMetaConnection connection = ConnectionTestData.Connection(ConnectionTestData.FakeCiphertext(3)) with { PageToken = ConnectionTestData.FakeCiphertext(4) };
                    await setup.Connections.SaveCurrentAsync(connection, s_now, CancellationToken.None);
                    Assert.True((await setup.Connections.SetStateAsync(connection.ConnectionId, PublishingPlatform.Facebook, ConnectionState.NotConnected, s_now, CancellationToken.None)).IsOk);
                    return new Scenario(
                        new SnapshotKeys(Guid.Empty, Guid.Empty, Guid.Empty, connection.ConnectionId),
                        async stores => (operation == "ClearTokens"
                            ? await stores.Connections.ClearTokensAsync(connection.ConnectionId, s_now.AddMinutes(1), CancellationToken.None)
                            : await stores.Connections.SetStateAsync(connection.ConnectionId, PublishingPlatform.Instagram, ConnectionState.NotConnected, s_now.AddMinutes(1), CancellationToken.None)).IsOk);
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown operation.");
        }
    }

    private static SnapshotKeys KeysOf(NewApproval request, PublishJobRecord job) =>
        new(request.ApprovalId, job.JobId, request.Snapshot.Content.PreparedImage.Id);

    private sealed record Scenario(SnapshotKeys Keys, Func<StoreSet, Task<bool>> RunAsync);
}

/// <summary>Fake Meta connection rows for the SQL store tests: opaque ciphertext bytes only, never a real credential and never produced by a vault.</summary>
internal static class ConnectionTestData
{
    public static ProtectedToken FakeCiphertext(byte seed) => new([seed, 0xCA, 0xFE, 0xBA, 0xBE, (byte)(seed + 1), 0x01, 0x02]);

    public static NewMetaConnection Connection(ProtectedToken userToken) =>
        new(
            Guid.NewGuid(),
            MetaRoute.FacebookLogin,
            ConnectionState.Active,
            ConnectionState.Active,
            ["pages_manage_posts", "instagram_content_publish"],
            "long-lived",
            PublishingTestData.Now,
            PublishingTestData.Now.AddDays(60),
            null,
            userToken,
            null,
            "ABCD",
            "fake-page-100",
            "fake-ig-200");
}
