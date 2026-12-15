using IntegrationTests.Persistence;
using Microsoft.Data.SqlClient;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Fencing checks, the job lease trigger and the attempt immutability triggers, with single-row and multi-row direct SQL
/// writes. The job row is the only write fence; an attempt is never rewritten once its outcome is final.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class PublishingJobAttemptTriggerTests
{
    private const int CheckViolation = 547;
    private const int NoDelete = 50001;
    private const int ImmutableColumn = 50010;
    private const int IllegalChange = 50011;
    private const int WriteOnce = 50012;
    private const int LeaseWithoutAttempt = 50014;
    private static readonly DateTimeOffset s_lease = PublishingDb.Now.AddMinutes(5);
    private static readonly DateTimeOffset s_recorded = PublishingDb.Now.AddMinutes(1);
    private readonly PublishingDb _db;
    public PublishingJobAttemptTriggerTests(SqlServerDatabaseFixture fixture)
    {
        _db = new PublishingDb(fixture.ConnectionString);
    }
    [Fact]
    public async Task Update_OwnerEventRaisesTheTokenOfAnUnclaimedJobWithoutAnAttempt_IsAcceptedAsync()
    {
        Guid jobId = await NewJobAsync();
        await _db.ExecuteAsync("UPDATE PublishJobs SET Status = 'Held', HoldReason = 'PublishingDisabled', FencingToken = FencingToken + 1 WHERE Id = @id", new SqlParameter("@id", jobId));
        Assert.Equal(1L, (long)(await _db.ColumnAsync("PublishJobs", jobId, "FencingToken"))!);
        Assert.Null(await _db.ColumnAsync("PublishJobs", jobId, "CurrentAttemptId"));
    }
    [Fact]
    public async Task Update_NegativeToken_IsRefusedByTheCheckAsync()
    {
        Guid jobId = await NewJobAsync();
        await _db.ExpectErrorAsync(CheckViolation, "UPDATE PublishJobs SET FencingToken = -1 WHERE Id = @id", new SqlParameter("@id", jobId));
    }
    [Fact]
    public async Task Update_AttemptIdWithTokenZero_IsRefusedByTheCheckAsync()
    {
        Guid jobId = await NewJobAsync();
        Guid attemptId = await _db.InsertAttemptAsync(jobId);
        await _db.ExpectErrorAsync(CheckViolation, "UPDATE PublishJobs SET CurrentAttemptId = @attempt WHERE Id = @id", new SqlParameter("@attempt", attemptId), new SqlParameter("@id", jobId));
    }
    [Fact]
    public async Task Update_EmptyGuidAsAttemptId_IsRefusedByTheCheckAsync()
    {
        Guid jobId = await NewJobAsync();
        await _db.ExpectErrorAsync(CheckViolation, "UPDATE PublishJobs SET FencingToken = 1, CurrentAttemptId = '00000000-0000-0000-0000-000000000000' WHERE Id = @id", new SqlParameter("@id", jobId));
    }
    [Fact]
    public async Task Update_ClaimWithItsAttemptInserted_IsAcceptedAndCreatesTheLeaseAsync()
    {
        Guid jobId = await NewJobAsync();
        Guid attemptId = await _db.InsertAttemptAsync(jobId);
        await ClaimAsync(jobId, attemptId, 1);
        Assert.Equal(attemptId, (Guid)(await _db.ColumnAsync("PublishJobs", jobId, "CurrentAttemptId"))!);
    }
    [Fact]
    public async Task Update_LeaseWithoutAnAttempt_IsRefusedAsync()
    {
        Guid jobId = await NewJobAsync();
        await _db.ExpectErrorAsync(LeaseWithoutAttempt, "UPDATE PublishJobs SET Status = 'Preparing', FencingToken = 1, ClaimedAtUtc = @at, LeaseExpiresAtUtc = @lease WHERE Id = @id", new SqlParameter("@at", PublishingDb.Now), new SqlParameter("@lease", s_lease), new SqlParameter("@id", jobId));
        Assert.Equal("Scheduled", (string)(await _db.ColumnAsync("PublishJobs", jobId, "Status"))!);
    }
    [Fact]
    public async Task Update_LeaseReferencingAnAttemptThatDoesNotExist_IsRefusedAsync()
    {
        Guid jobId = await NewJobAsync();
        await _db.ExpectErrorAsync(LeaseWithoutAttempt, ClaimSql, ClaimParameters(jobId, Guid.NewGuid(), 1));
    }
    [Fact]
    public async Task Update_LeaseReferencingAnAttemptOfAnotherJob_IsRefusedAsync()
    {
        Guid jobId = await NewJobAsync();
        Guid otherJob = await NewJobAsync();
        Guid foreignAttempt = await _db.InsertAttemptAsync(otherJob);
        await _db.ExpectErrorAsync(LeaseWithoutAttempt, ClaimSql, ClaimParameters(jobId, foreignAttempt, 1));
    }
    [Fact]
    public async Task Insert_JobWithALeaseAndNoMatchingAttempt_IsRefusedAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        Dictionary<string, object?> row = PublishingDb.With(PublishingDb.JobRow(approvalId), "Status", "Preparing", "FencingToken", 1L, "CurrentAttemptId", Guid.NewGuid(), "ClaimedAtUtc", PublishingDb.Now, "LeaseExpiresAtUtc", s_lease);
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => _db.InsertAsync("PublishJobs", row));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == LeaseWithoutAttempt);
    }
    [Fact]
    public async Task Update_ReconciliationClaimKeepsTheExistingAttemptAndRaisesTheToken_IsAcceptedAsync()
    {
        Guid jobId = await NewJobAsync();
        Guid attemptId = await _db.InsertAttemptAsync(jobId);
        await ClaimAsync(jobId, attemptId, 1);
        await _db.UpdateAsync("PublishAttempts", attemptId, "PublishCallStartedAtUtc", PublishingDb.Now, "Outcome", "TimeoutAfterSend", "OutcomeRecordedAtUtc", s_recorded, "CompletedAtUtc", s_recorded);
        await _db.ExecuteAsync("UPDATE PublishJobs SET Status = 'PublishingOutcomeUnknown', ClaimedAtUtc = NULL, LeaseExpiresAtUtc = NULL WHERE Id = @id", new SqlParameter("@id", jobId));
        await _db.ExecuteAsync("UPDATE PublishJobs SET FencingToken = FencingToken + 1, ClaimedAtUtc = @at, LeaseExpiresAtUtc = @lease WHERE Id = @id", new SqlParameter("@at", s_recorded), new SqlParameter("@lease", s_lease), new SqlParameter("@id", jobId));
        Assert.Equal(2L, (long)(await _db.ColumnAsync("PublishJobs", jobId, "FencingToken"))!);
        Assert.Equal(1, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishAttempts WHERE JobId = @id", new SqlParameter("@id", jobId)));
    }
    [Fact]
    public async Task Update_ManyJobsOneLeaseHasNoValidAttempt_RefusesAllRowsAsync()
    {
        Guid jobA = await NewJobAsync();
        Guid jobB = await NewJobAsync();
        Guid attemptA = await _db.InsertAttemptAsync(jobA);
        Guid attemptB = await _db.InsertAttemptAsync(jobB);
        const string sql = "UPDATE PublishJobs SET Status = 'Preparing', FencingToken = 1, ClaimedAtUtc = @at, LeaseExpiresAtUtc = @lease, " +
            "CurrentAttemptId = CASE Id WHEN @jobA THEN @attemptA ELSE @second END WHERE Id IN (@jobA, @jobB)";
        SqlParameter[] WithSecond(Guid second) =>
        [
            new SqlParameter("@at", PublishingDb.Now),
            new SqlParameter("@lease", s_lease),
            new SqlParameter("@jobA", jobA),
            new SqlParameter("@jobB", jobB),
            new SqlParameter("@attemptA", attemptA),
            new SqlParameter("@second", second),
        ];
        await _db.ExpectErrorAsync(LeaseWithoutAttempt, sql, WithSecond(Guid.NewGuid()));
        Assert.Equal(2, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishJobs WHERE Id IN (@jobA, @jobB) AND Status = 'Scheduled'", new SqlParameter("@jobA", jobA), new SqlParameter("@jobB", jobB)));
        await _db.ExecuteAsync(sql, WithSecond(attemptB));
        Assert.Equal(2, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishJobs WHERE Id IN (@jobA, @jobB) AND Status = 'Preparing'", new SqlParameter("@jobA", jobA), new SqlParameter("@jobB", jobB)));
    }
    [Fact]
    public async Task Delete_Job_IsRefusedForOneOrManyRowsAsync()
    {
        Guid jobA = await NewJobAsync();
        Guid jobB = await NewJobAsync();
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishJobs WHERE Id = '{jobA}'");
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishJobs WHERE Id IN ('{jobA}', '{jobB}')");
        Assert.Equal(2, await _db.CountAsync("PublishJobs", jobA, jobB));
    }
    [Fact]
    public async Task Update_JobKeyOrCreatedAt_IsRefusedAsync()
    {
        Guid jobId = await NewJobAsync();
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishJobs SET Id = @new WHERE Id = @id", new SqlParameter("@new", Guid.NewGuid()), new SqlParameter("@id", jobId));
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishJobs SET CreatedAtUtc = @at WHERE Id = @id", new SqlParameter("@at", s_lease), new SqlParameter("@id", jobId));
    }
    [Fact]
    public async Task Update_JobsRemoteIdsAndStatus_AreAcceptedAsync()
    {
        Guid jobId = await NewJobAsync();
        await _db.ExecuteAsync("UPDATE PublishJobs SET RemotePostId = N'post-1', RemotePostUrl = N'https://example.test/p/1', Status = 'Published', TerminalAtUtc = @at WHERE Id = @id", new SqlParameter("@at", s_recorded), new SqlParameter("@id", jobId));
        Assert.Equal("Published", (string)(await _db.ColumnAsync("PublishJobs", jobId, "Status"))!);
    }
    [Fact]
    public async Task Update_AttemptPendingToSucceededWithRemoteIds_IsAcceptedAsync()
    {
        Guid attemptId = await NewAttemptAsync();
        await _db.UpdateAsync("PublishAttempts", attemptId, "PublishCallStartedAtUtc", PublishingDb.Now, "RemoteContainerId", "c-1");
        await _db.UpdateAsync("PublishAttempts", attemptId, "Outcome", "Succeeded", "OutcomeRecordedAtUtc", s_recorded, "CompletedAtUtc", s_recorded, "RemotePostId", "p-1", "DetailRedacted", "ok");
        Assert.Equal("Succeeded", (string)(await _db.ColumnAsync("PublishAttempts", attemptId, "Outcome"))!);
    }
    [Fact]
    public async Task Update_OnlyUpdatedAtOfAFinalAttempt_IsAcceptedAsync()
    {
        Guid attemptId = await NewAttemptAsync();
        await RecordAsync(attemptId, "Succeeded");
        await _db.UpdateAsync("PublishAttempts", attemptId, "UpdatedAtUtc", s_lease);
        Assert.Equal("Succeeded", (string)(await _db.ColumnAsync("PublishAttempts", attemptId, "Outcome"))!);
    }
    [Theory]
    [InlineData("Succeeded", "ReconciledNoMatch")]
    [InlineData("ReconciledNoMatch", "Succeeded")]
    [InlineData("TransientFailure", "Succeeded")]
    [InlineData("PlatformRejected", "ReconciledNoMatch")]
    public async Task Update_OutcomeOfAFinalAttempt_IsRefusedAsync(string finalOutcome, string newOutcome)
    {
        Guid attemptId = await NewAttemptAsync();
        await RecordAsync(attemptId, finalOutcome);
        await _db.ExpectErrorAsync(IllegalChange, "UPDATE PublishAttempts SET Outcome = @new WHERE Id = @id", new SqlParameter("@new", newOutcome), new SqlParameter("@id", attemptId));
        Assert.Equal(finalOutcome, (string)(await _db.ColumnAsync("PublishAttempts", attemptId, "Outcome"))!);
    }
    [Theory]
    [InlineData("DetailRedacted")]
    [InlineData("OutcomeRecordedAtUtc")]
    [InlineData("CompletedAtUtc")]
    public async Task Update_OtherColumnsOfARecordedAttempt_AreRefusedAsync(string column)
    {
        Guid attemptId = await NewAttemptAsync();
        await RecordAsync(attemptId, "Succeeded");
        object value = column == "DetailRedacted" ? "rewritten" : s_lease;
        await _db.ExpectErrorAsync(IllegalChange, $"UPDATE PublishAttempts SET [{column}] = @value WHERE Id = @id", PublishingDb.Parameter("@value", value), new SqlParameter("@id", attemptId));
    }
    [Theory]
    [InlineData("TimeoutAfterSend", "Succeeded")]
    [InlineData("TimeoutAfterSend", "ReconciledNoMatch")]
    [InlineData("ConnectionLostAfterSend", "Succeeded")]
    [InlineData("ConnectionLostAfterSend", "ReconciledNoMatch")]
    [InlineData("OutcomeUnknown", "Succeeded")]
    [InlineData("OutcomeUnknown", "ReconciledNoMatch")]
    public async Task Update_UncertainOutcome_CanBeResolvedExactlyOnceAsync(string uncertain, string resolved)
    {
        Guid attemptId = await NewAttemptAsync();
        await RecordAsync(attemptId, uncertain);
        await _db.UpdateAsync("PublishAttempts", attemptId, "Outcome", resolved, "OutcomeRecordedAtUtc", s_lease, "CompletedAtUtc", s_lease, "RemotePostId", resolved == "Succeeded" ? "p-9" : null);
        Assert.Equal(resolved, (string)(await _db.ColumnAsync("PublishAttempts", attemptId, "Outcome"))!);
        string other = resolved == "Succeeded" ? "ReconciledNoMatch" : "Succeeded";
        await _db.ExpectErrorAsync(IllegalChange, "UPDATE PublishAttempts SET Outcome = @other WHERE Id = @id", new SqlParameter("@other", other), new SqlParameter("@id", attemptId));
    }
    [Theory]
    [InlineData("TimeoutAfterSend")]
    [InlineData("OutcomeUnknown")]
    public async Task Update_UncertainOutcomeToAnotherOutcome_IsRefusedAsync(string uncertain)
    {
        Guid attemptId = await NewAttemptAsync();
        await RecordAsync(attemptId, uncertain);
        await _db.ExpectErrorAsync(IllegalChange, "UPDATE PublishAttempts SET Outcome = 'TransientFailure' WHERE Id = @id", new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(IllegalChange, "UPDATE PublishAttempts SET DetailRedacted = N'rewritten' WHERE Id = @id", new SqlParameter("@id", attemptId));
    }
    [Fact]
    public async Task Update_PendingAttemptRecordsAnUncertainOutcome_IsAcceptedAsync()
    {
        Guid attemptId = await NewAttemptAsync();
        await RecordAsync(attemptId, "OutcomeUnknown");
        Assert.Equal("OutcomeUnknown", (string)(await _db.ColumnAsync("PublishAttempts", attemptId, "Outcome"))!);
    }
    [Fact]
    public async Task Update_PublishCallStartedAndRemoteIds_AreWriteOnceAsync()
    {
        Guid attemptId = await NewAttemptAsync();
        await _db.UpdateAsync("PublishAttempts", attemptId, "PublishCallStartedAtUtc", PublishingDb.Now, "RemoteContainerId", "c-1", "RemotePostId", "p-1");
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishAttempts SET PublishCallStartedAtUtc = @at WHERE Id = @id", new SqlParameter("@at", s_lease), new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishAttempts SET PublishCallStartedAtUtc = NULL WHERE Id = @id", new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishAttempts SET RemoteContainerId = N'c-2' WHERE Id = @id", new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishAttempts SET RemotePostId = NULL WHERE Id = @id", new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishAttempts SET RemotePostId = N'P-1' WHERE Id = @id", new SqlParameter("@id", attemptId));
    }
    [Fact]
    public async Task Update_ProtectedAttemptColumns_AreRefusedAsync()
    {
        (Guid _, Guid jobId, Guid attemptId) = await NewAttemptWithJobAsync();
        Guid otherJob = await NewJobAsync();
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishAttempts SET JobId = @other WHERE Id = @id", new SqlParameter("@other", otherJob), new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishAttempts SET Destination = N'page-2' WHERE Id = @id", new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishAttempts SET Destination = N'PAGE-1' WHERE Id = @id", new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishAttempts SET AttemptNumber = 5 WHERE Id = @id", new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishAttempts SET FencingToken = 9 WHERE Id = @id", new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishAttempts SET StartedAtUtc = @at WHERE Id = @id", new SqlParameter("@at", s_lease), new SqlParameter("@id", attemptId));
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishAttempts SET Id = @new WHERE Id = @id", new SqlParameter("@new", Guid.NewGuid()), new SqlParameter("@id", attemptId));
        Assert.Equal(jobId, (Guid)(await _db.ColumnAsync("PublishAttempts", attemptId, "JobId"))!);
    }
    [Fact]
    public async Task Update_ManyAttemptsOneViolates_RefusesAllRowsAsync()
    {
        Guid first = await NewAttemptAsync();
        Guid second = await NewAttemptAsync();
        await RecordAsync(second, "Succeeded");
        await _db.ExpectErrorAsync(
            IllegalChange,
            "UPDATE PublishAttempts SET Outcome = 'TransientFailure', OutcomeRecordedAtUtc = @at, CompletedAtUtc = @at WHERE Id IN (@first, @second)",
            new SqlParameter("@at", s_lease),
            new SqlParameter("@first", first),
            new SqlParameter("@second", second));
        Assert.Equal("Pending", (string)(await _db.ColumnAsync("PublishAttempts", first, "Outcome"))!);
    }
    [Fact]
    public async Task Update_ManyPendingAttempts_AreAcceptedAsync()
    {
        Guid first = await NewAttemptAsync();
        Guid second = await NewAttemptAsync();
        int affected = await _db.ExecuteAsync("UPDATE PublishAttempts SET Outcome = 'TransientFailure', OutcomeRecordedAtUtc = @at, CompletedAtUtc = @at WHERE Id IN (@first, @second)", new SqlParameter("@at", s_lease), new SqlParameter("@first", first), new SqlParameter("@second", second));
        Assert.Equal(2, affected);
    }
    [Fact]
    public async Task Delete_Attempt_IsRefusedForOneOrManyRowsAsync()
    {
        Guid first = await NewAttemptAsync();
        Guid second = await NewAttemptAsync();
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishAttempts WHERE Id = '{first}'");
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishAttempts WHERE Id IN ('{first}', '{second}')");
        Assert.Equal(2, await _db.CountAsync("PublishAttempts", first, second));
    }
    private const string ClaimSql = "UPDATE PublishJobs SET Status = 'Preparing', FencingToken = @token, CurrentAttemptId = @attempt, ClaimedAtUtc = @at, LeaseExpiresAtUtc = @lease WHERE Id = @id";
    private static SqlParameter[] ClaimParameters(Guid jobId, Guid attemptId, long token) =>
    [
        new SqlParameter("@token", token),
        new SqlParameter("@attempt", attemptId),
        new SqlParameter("@at", PublishingDb.Now),
        new SqlParameter("@lease", s_lease),
        new SqlParameter("@id", jobId),
    ];
    private Task<int> ClaimAsync(Guid jobId, Guid attemptId, long token) => _db.ExecuteAsync(ClaimSql, ClaimParameters(jobId, attemptId, token));
    private async Task<Guid> NewJobAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        return await _db.InsertJobAsync(approvalId);
    }
    private async Task<Guid> NewAttemptAsync() => (await NewAttemptWithJobAsync()).AttemptId;
    private async Task<(Guid ApprovalId, Guid JobId, Guid AttemptId)> NewAttemptWithJobAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        Guid jobId = await _db.InsertJobAsync(approvalId);
        return (approvalId, jobId, await _db.InsertAttemptAsync(jobId));
    }
    private Task RecordAsync(Guid attemptId, string outcome)
    {
        bool afterSend = outcome is "TimeoutAfterSend" or "ConnectionLostAfterSend";
        return _db.UpdateAsync(
            "PublishAttempts",
            attemptId,
            "PublishCallStartedAtUtc",
            afterSend || outcome == "Succeeded" ? PublishingDb.Now : null,
            "Outcome",
            outcome,
            "OutcomeRecordedAtUtc",
            s_recorded,
            "CompletedAtUtc",
            s_recorded);
    }
}
