using IntegrationTests.Persistence;
using Microsoft.Data.SqlClient;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Trigger tests for <c>PublishApprovals</c> and the D3 invariant (an approval is only Approved after its job and evidence
/// exist), with single-row and multi-row direct SQL writes.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class PublishingApprovalTriggerTests
{
    private const int NoDelete = 50001;
    private const int ImmutableColumn = 50010;
    private const int IllegalChange = 50011;
    private const int WriteOnce = 50012;
    private const int Lifecycle = 50013;
    private static readonly DateTimeOffset s_later = PublishingDb.Now.AddMinutes(5);
    private readonly PublishingDb _db;
    public PublishingApprovalTriggerTests(SqlServerDatabaseFixture fixture)
    {
        _db = new PublishingDb(fixture.ConnectionString);
    }
    [Fact]
    public async Task Insert_ApprovalAsApproved_IsRefusedAndNothingIsStoredAsync()
    {
        Guid draftId = await _db.InsertDraftAsync();
        Guid imageId = await _db.InsertImageAsync();
        Dictionary<string, object?> row = PublishingDb.With(PublishingDb.ApprovalRow(draftId, imageId), "State", "Approved", "ApprovedAtUtc", PublishingDb.Now);
        await _db.ExpectErrorAsync(Lifecycle, async connection => await PublishingDb.InsertAsync(connection, null, "PublishApprovals", row));
        Assert.Equal(0, await _db.CountAsync("PublishApprovals", (Guid)row["Id"]!));
    }
    [Fact]
    public async Task Insert_ManyApprovalsOneAlreadyApproved_RefusesTheWholeStatementAsync()
    {
        Guid draftA = await _db.InsertDraftAsync();
        Guid draftB = await _db.InsertDraftAsync();
        Guid imageId = await _db.InsertImageAsync();
        Dictionary<string, object?> pending = PublishingDb.ApprovalRow(draftA, imageId);
        Dictionary<string, object?> approved = PublishingDb.With(PublishingDb.ApprovalRow(draftB, imageId), "State", "Approved", "ApprovedAtUtc", PublishingDb.Now);
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => _db.InsertManyAsync("PublishApprovals", [pending, approved]));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == Lifecycle);
        Assert.Equal(0, await _db.CountAsync("PublishApprovals", (Guid)pending["Id"]!, (Guid)approved["Id"]!));
    }
    [Fact]
    public async Task Insert_ManyPendingApprovals_IsAcceptedAsync()
    {
        Guid draftA = await _db.InsertDraftAsync();
        Guid draftB = await _db.InsertDraftAsync();
        Guid imageId = await _db.InsertImageAsync();
        Dictionary<string, object?> first = PublishingDb.ApprovalRow(draftA, imageId);
        Dictionary<string, object?> second = PublishingDb.ApprovalRow(draftB, imageId);
        await _db.InsertManyAsync("PublishApprovals", [first, second]);
        Assert.Equal(2, await _db.CountAsync("PublishApprovals", (Guid)first["Id"]!, (Guid)second["Id"]!));
    }
    public static TheoryData<string, object?> ImmutableChanges() => new()
    {
        { "Caption", "Edited caption" },
        { "PlannedAtUtc", PublishingDb.Now.AddDays(9) },
        { "PlannedLocalDateTime", new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Unspecified) },
        { "SchedulingZoneId", "Europe/Paris" },
        { "FallbackOccurrence", "First" },
        { "PostIntent", "Recap" },
        { "ImageRemediationKind", "Crop" },
        { "ImageRemediationParameters", "crop:x=1" },
        { "ImageConfirmedAtUtc", PublishingDb.Now.AddHours(3) },
        { "SourceType", "Event" },
        { "SourceId", Guid.Parse("11111111-1111-1111-1111-111111111111") },
        { "AcknowledgedWarningCodes", "StageChanged" },
        { "ContentHash", "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc" },
        { "PreparedImageSha256", "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd" },
        { "InvalidationFingerprint", "{\"v\":2}" },
        { "CreatedBy", Guid.Parse("22222222-2222-2222-2222-222222222222") },
        { "CreatedAtUtc", PublishingDb.Now.AddDays(-1) },
        { "Platform", "Instagram" },
        { "DraftId", "{DRAFT}" },
        { "PreparedImageId", "{IMAGE}" },
    };
    [Theory]
    [MemberData(nameof(ImmutableChanges))]
    public async Task Update_ImmutableApprovalColumn_IsRefusedAndTheValueIsUnchangedAsync(string column, object? newValue)
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        object? resolved = newValue switch { "{DRAFT}" => await _db.InsertDraftAsync(), "{IMAGE}" => await _db.InsertImageAsync(), _ => newValue };
        object? before = await _db.ColumnAsync("PublishApprovals", approvalId, column);
        await _db.ExpectErrorAsync(ImmutableColumn, $"UPDATE PublishApprovals SET [{column}] = @value WHERE Id = @id", PublishingDb.Parameter("@value", resolved), new SqlParameter("@id", approvalId));
        Assert.Equal(before, await _db.ColumnAsync("PublishApprovals", approvalId, column));
    }
    [Fact]
    public async Task Update_ManyApprovalsOneRowViolatesImmutability_RefusesAllRowsAsync()
    {
        Guid[] ids = await InsertPendingApprovalsAsync(3);
        await _db.ExpectErrorAsync(ImmutableColumn, $"UPDATE PublishApprovals SET Caption = CASE WHEN Id = '{ids[1]}' THEN N'changed' ELSE Caption END, StateChangedAtUtc = @at WHERE Id IN ({Ids(ids)})", new SqlParameter("@at", s_later));
        Assert.Equal(3, await _db.ScalarAsync<int>($"SELECT COUNT(*) FROM PublishApprovals WHERE Id IN ({Ids(ids)}) AND Caption = N'Hello from the market' AND StateChangedAtUtc = @now", new SqlParameter("@now", PublishingDb.Now)));
    }
    [Fact]
    public async Task Update_ManyApprovalsMutableColumnOnly_IsAcceptedAsync()
    {
        Guid[] ids = await InsertPendingApprovalsAsync(3);
        int affected = await _db.ExecuteAsync($"UPDATE PublishApprovals SET StateChangedAtUtc = @at, UpdatedAtUtc = @at WHERE Id IN ({Ids(ids)})", new SqlParameter("@at", s_later));
        Assert.Equal(3, affected);
    }
    [Fact]
    public async Task Update_PrimaryKey_IsRefusedAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishApprovals SET Id = @new WHERE Id = @id", new SqlParameter("@new", Guid.NewGuid()), new SqlParameter("@id", approvalId));
    }
    [Theory]
    [InlineData("Pending", "Withdrawn")]
    [InlineData("Pending", "Invalidated")]
    [InlineData("Approved", "Withdrawn")]
    [InlineData("Approved", "Invalidated")]
    public async Task Update_AllowedStateChange_IsAcceptedAsync(string from, string to)
    {
        Guid approvalId = await CreateApprovalInStateAsync(from);
        await MoveAsync(approvalId, to);
        Assert.Equal(to, (string)(await _db.ColumnAsync("PublishApprovals", approvalId, "State"))!);
    }
    [Theory]
    [InlineData("Withdrawn", "Pending")]
    [InlineData("Withdrawn", "Approved")]
    [InlineData("Invalidated", "Approved")]
    [InlineData("Invalidated", "Withdrawn")]
    [InlineData("Approved", "Pending")]
    public async Task Update_IllegalStateChange_IsRefusedAsync(string from, string to)
    {
        Guid approvalId = await CreateApprovalInStateAsync(from);
        string trigger = to == "Invalidated" ? "'CaptionEdited'" : "NULL";
        string approvedAt = to == "Approved" ? "@at" : to == "Pending" ? "NULL" : "ApprovedAtUtc";
        await _db.ExpectErrorAsync(
            IllegalChange,
            $"UPDATE PublishApprovals SET State = '{to}', ApprovedAtUtc = {approvedAt}, InvalidatedTrigger = {trigger} WHERE Id = @id",
            new SqlParameter("@at", PublishingDb.Now),
            new SqlParameter("@id", approvalId));
        Assert.Equal(from, (string)(await _db.ColumnAsync("PublishApprovals", approvalId, "State"))!);
    }
    [Fact]
    public async Task Update_ApprovedAtAfterApproval_IsRefusedAsync()
    {
        ApprovedGraph graph = await _db.InsertApprovedGraphAsync();
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishApprovals SET ApprovedAtUtc = @at WHERE Id = @id", new SqlParameter("@at", s_later), new SqlParameter("@id", graph.ApprovalId));
    }
    [Fact]
    public async Task Update_ApprovedAtSetWithoutTheApprovedStep_IsRefusedAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishApprovals SET State = 'Invalidated', InvalidatedTrigger = 'CaptionEdited', ApprovedAtUtc = @at WHERE Id = @id", new SqlParameter("@at", s_later), new SqlParameter("@id", approvalId));
    }
    [Fact]
    public async Task Update_InvalidatedTriggerAfterInvalidation_IsRefusedAsync()
    {
        Guid approvalId = await CreateApprovalInStateAsync("Invalidated");
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishApprovals SET InvalidatedTrigger = 'PhotosChanged' WHERE Id = @id", new SqlParameter("@id", approvalId));
    }
    [Fact]
    public async Task Delete_Approval_IsRefusedForOneOrManyRowsAsync()
    {
        Guid[] ids = await InsertPendingApprovalsAsync(2);
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishApprovals WHERE Id = '{ids[0]}'");
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishApprovals WHERE Id IN ({Ids(ids)})");
        Assert.Equal(2, await _db.CountAsync("PublishApprovals", ids));
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Update_ToApprovedWithoutJobOrEvidence_IsRefusedAsync(bool withJob, bool withEvidence)
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        if (withJob)
        {
            await _db.InsertJobAsync(approvalId);
        }
        if (withEvidence)
        {
            await _db.InsertEvidenceAsync(approvalId);
        }
        await _db.ExpectErrorAsync(Lifecycle, "UPDATE PublishApprovals SET State = 'Approved', ApprovedAtUtc = @at WHERE Id = @id", new SqlParameter("@at", PublishingDb.Now), new SqlParameter("@id", approvalId));
        Assert.Equal("Pending", (string)(await _db.ColumnAsync("PublishApprovals", approvalId, "State"))!);
    }
    [Fact]
    public async Task Update_ManyToApprovedOneLacksItsJob_RefusesAllRowsAsync()
    {
        Guid[] ids = await InsertPendingApprovalsAsync(3);
        await _db.InsertJobAsync(ids[0]);
        await _db.InsertEvidenceAsync(ids[0]);
        await _db.InsertJobAsync(ids[1]);
        await _db.InsertEvidenceAsync(ids[1]);
        await _db.InsertEvidenceAsync(ids[2]);
        await _db.ExpectErrorAsync(Lifecycle, $"UPDATE PublishApprovals SET State = 'Approved', ApprovedAtUtc = @at WHERE Id IN ({Ids(ids)})", new SqlParameter("@at", PublishingDb.Now));
        Assert.Equal(3, await _db.ScalarAsync<int>($"SELECT COUNT(*) FROM PublishApprovals WHERE Id IN ({Ids(ids)}) AND State = 'Pending'"));
        await _db.InsertJobAsync(ids[2]);
        await _db.ExecuteAsync($"UPDATE PublishApprovals SET State = 'Approved', ApprovedAtUtc = @at WHERE Id IN ({Ids(ids)})", new SqlParameter("@at", PublishingDb.Now));
        Assert.Equal(3, await _db.ScalarAsync<int>($"SELECT COUNT(*) FROM PublishApprovals WHERE Id IN ({Ids(ids)}) AND State = 'Approved'"));
    }
    [Fact]
    public async Task Sequence_PendingApprovalJobEvidenceThenApproved_InOneTransaction_SucceedsAsync()
    {
        ApprovedGraph graph = await _db.InsertApprovedGraphAsync();
        Assert.Equal("Approved", (string)(await _db.ColumnAsync("PublishApprovals", graph.ApprovalId, "State"))!);
        Assert.Equal(1, await _db.CountAsync("PublishJobs", graph.JobId));
        Assert.Equal(1, await _db.CountAsync("PublishEvidence", graph.EvidenceId));
    }
    [Fact]
    public async Task Sequence_FailureAfterTheApprovalInsert_LeavesNoApprovalAsync()
    {
        Guid draftId = await _db.InsertDraftAsync();
        Guid imageId = await _db.InsertImageAsync();
        Dictionary<string, object?> approval = PublishingDb.ApprovalRow(draftId, imageId);
        Dictionary<string, object?> job = PublishingDb.JobRow((Guid)approval["Id"]!);
        Dictionary<string, object?> badEvidence = PublishingDb.With(PublishingDb.EvidenceRow((Guid)approval["Id"]!), "ImageMimeType", "image/png");
        await using SqlConnection connection = await _db.OpenAsync();
        await using SqlTransaction transaction = connection.BeginTransaction();
        await PublishingDb.InsertAsync(connection, transaction, "PublishApprovals", approval);
        await PublishingDb.InsertAsync(connection, transaction, "PublishJobs", job);
        await Assert.ThrowsAsync<SqlException>(() => PublishingDb.InsertAsync(connection, transaction, "PublishEvidence", badEvidence));
        await transaction.RollbackAsync();
        Assert.Equal(0, await _db.CountAsync("PublishApprovals", (Guid)approval["Id"]!));
        Assert.Equal(0, await _db.CountAsync("PublishJobs", (Guid)job["Id"]!));
    }
    [Fact]
    public async Task Delete_JobOrEvidenceOfAnApprovedApproval_IsRefusedAsync()
    {
        ApprovedGraph graph = await _db.InsertApprovedGraphAsync();
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishJobs WHERE Id = '{graph.JobId}'");
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishEvidence WHERE Id = '{graph.EvidenceId}'");
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishApprovals WHERE Id = '{graph.ApprovalId}'");
        Assert.Equal(1, await _db.CountAsync("PublishJobs", graph.JobId));
        Assert.Equal(1, await _db.CountAsync("PublishEvidence", graph.EvidenceId));
        Assert.Equal(1, await _db.CountAsync("PublishApprovals", graph.ApprovalId));
    }
    [Fact]
    public async Task Update_JobApprovalIdOfAnApprovedApproval_IsRefusedAsync()
    {
        ApprovedGraph graph = await _db.InsertApprovedGraphAsync();
        (Guid otherApproval, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishJobs SET ApprovalId = @other WHERE Id = @job", new SqlParameter("@other", otherApproval), new SqlParameter("@job", graph.JobId));
        Assert.Equal(graph.ApprovalId, (Guid)(await _db.ColumnAsync("PublishJobs", graph.JobId, "ApprovalId"))!);
    }
    private async Task<Guid[]> InsertPendingApprovalsAsync(int count)
    {
        List<Guid> ids = [];
        for (int index = 0; index < count; index++)
        {
            (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
            ids.Add(approvalId);
        }
        return [.. ids];
    }
    private async Task<Guid> CreateApprovalInStateAsync(string state)
    {
        if (state == "Approved")
        {
            return (await _db.InsertApprovedGraphAsync()).ApprovalId;
        }
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        if (state != "Pending")
        {
            await MoveAsync(approvalId, state);
        }
        return approvalId;
    }
    private Task MoveAsync(Guid approvalId, string state) => state == "Invalidated"
        ? _db.UpdateAsync("PublishApprovals", approvalId, "State", state, "InvalidatedTrigger", "CaptionEdited", "StateChangedAtUtc", s_later)
        : _db.UpdateAsync("PublishApprovals", approvalId, "State", state, "StateChangedAtUtc", s_later);
    private static string Ids(IEnumerable<Guid> ids) => string.Join(", ", ids.Select(id => $"'{id}'"));
}
