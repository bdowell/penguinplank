using Microsoft.Data.SqlClient;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Contracts;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// A worker restart (new store instances, new contexts, new connections) resuming from the database, and the immutable-column,
/// append-only and restrict-delete rules the database enforces on rows the stores wrote.
/// </summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingRestartAndImmutabilityTests(PublishingStoreDatabase database)
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    [Fact]
    public async Task Stores_RebuiltAtEachStepOfAnInterruptedPublication_ResumeWithoutDuplicatingAttemptsEvidenceOrAuditAsync()
    {
        SqlPublishingStoreHarness first = database.CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(first);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(first, job.JobId);

        PublishJobRecord current = Assert.IsType<PublishJobRecord>(await first.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        var replayable = new TakeoverRequest(job.JobId, current.FencingToken, claim.AttemptId, current.Version, PublishEvent.LeaseExpiredOutcomeUnknown, s_now.AddMinutes(11));

        // Restart 1: the lease is gone and the process died with the call outstanding. The new instance takes over.
        SqlPublishingStoreHarness second = database.CreateHarness();
        TakeoverResult takeover = await second.Jobs.TryTakeOverExpiredLeaseAsync(replayable, CancellationToken.None);
        Assert.True(takeover.IsTakenOver);
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, takeover.JobStatus);

        // Restart 2: another instance repeats the same takeover (a replay) and is refused, then reconciles.
        SqlPublishingStoreHarness third = database.CreateHarness();
        Assert.Equal(TakeoverOutcome.StaleRead, (await third.Jobs.TryTakeOverExpiredLeaseAsync(replayable, CancellationToken.None)).Outcome);
        PublishClaim reconcile = await PublishingTestData.ReconciliationClaimAsync(third, job.JobId, s_now.AddMinutes(12));

        // Restart 3: the reconciler's process restarts and completes with the same claim; a replay of the completion is refused.
        SqlPublishingStoreHarness fourth = database.CreateHarness();
        PublicationCompletion completion = PublicationCompletion.ForReconciliationMatch(reconcile, s_now.AddMinutes(12), new RemoteIdWrite(null, "post-1", null), "post-1", s_now.AddSeconds(3), Guid.NewGuid());
        Assert.True((await fourth.Jobs.CompletePublicationAsync(completion, CancellationToken.None)).IsOk);
        SqlPublishingStoreHarness fifth = database.CreateHarness();
        Assert.False((await fifth.Jobs.CompletePublicationAsync(PublicationCompletion.ForReconciliationMatch(reconcile, s_now.AddMinutes(13), new RemoteIdWrite(null, "post-1", null), "post-1", s_now.AddSeconds(3), Guid.NewGuid()), CancellationToken.None)).IsOk);
        Assert.False((await fifth.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);

        var raw = new PublishingDb(database.ConnectionString);
        Assert.Single(await fifth.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
        Assert.Equal(1, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [PublishEvidence] WHERE [ApprovalId] = @id", new SqlParameter("@id", request.ApprovalId)));
        Assert.Equal(1, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [PublishAuditEntries] WHERE [JobId] = @id", new SqlParameter("@id", job.JobId)));
        Assert.Equal(1, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [PublishJobs] WHERE [ApprovalId] = @id", new SqlParameter("@id", request.ApprovalId)));
        Assert.Equal(PublishStatus.Published, (await fifth.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task RowsWrittenByTheStores_AreProtectedByTheImmutabilityAppendOnlyAndRestrictDeleteRulesAsync()
    {
        SqlPublishingStoreHarness harness = database.CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        Assert.True((await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForWorkerSuccess(claim, s_now.AddSeconds(30), new RemoteIdWrite(null, "post-1", null), "post-1", s_now.AddSeconds(25), Guid.NewGuid()),
            CancellationToken.None)).IsOk);
        Guid imageId = request.Snapshot.Content.PreparedImage.Id;
        var keys = new SnapshotKeys(request.ApprovalId, job.JobId, imageId);
        string before = await StoreSnapshot.TakeAsync(database.ConnectionString, keys);
        var raw = new PublishingDb(database.ConnectionString);
        SqlParameter[] ids =
        [
            new SqlParameter("@approval", request.ApprovalId),
            new SqlParameter("@job", job.JobId),
            new SqlParameter("@attempt", claim.AttemptId),
            new SqlParameter("@image", imageId),
            new SqlParameter("@draft", request.DraftId),
        ];

        string[] refused =
        [
            "UPDATE [PublishApprovals] SET [Caption] = N'changed' WHERE [Id] = @approval",
            "UPDATE [PublishApprovals] SET [PreparedImageId] = NEWID() WHERE [Id] = @approval",
            "UPDATE [PublishJobs] SET [CreatedAtUtc] = SYSUTCDATETIME() WHERE [Id] = @job",
            "UPDATE [PublishAttempts] SET [Outcome] = 'Pending' WHERE [Id] = @attempt",
            "UPDATE [PublishAttempts] SET [RemotePostId] = N'other' WHERE [Id] = @attempt",
            "UPDATE [PublishEvidence] SET [ImageSha256] = REPLICATE('f', 64) WHERE [ApprovalId] = @approval",
            "UPDATE [PublishEvidence] SET [RemotePublicationId] = N'other' WHERE [ApprovalId] = @approval",
            "UPDATE [PublishAuditEntries] SET [DetailRedacted] = N'rewritten' WHERE [JobId] = @job",
            "DELETE FROM [PublishAuditEntries] WHERE [JobId] = @job",
            "DELETE FROM [PublishEvidence] WHERE [ApprovalId] = @approval",
            "DELETE FROM [PublishAttempts] WHERE [JobId] = @job",
            "DELETE FROM [PublishJobs] WHERE [Id] = @job",
            "DELETE FROM [PublishApprovals] WHERE [Id] = @approval",
            "DELETE FROM [PreparedImages] WHERE [Id] = @image",
            "DELETE FROM [SocialDrafts] WHERE [Id] = @draft",
        ];

        foreach (string sql in refused)
        {
            SqlException exception = await Assert.ThrowsAsync<SqlException>(() => raw.ExecuteAsync(sql, [.. ids.Select(Clone)]));
            Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number is >= 50001 and <= 50014 or 547);
        }

        Assert.Equal(before, await StoreSnapshot.TakeAsync(database.ConnectionString, keys));
    }

    private static SqlParameter Clone(SqlParameter parameter) => new(parameter.ParameterName, parameter.Value);
}
