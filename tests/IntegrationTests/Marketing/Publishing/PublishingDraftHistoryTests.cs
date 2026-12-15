using IntegrationTests.Persistence;
using Microsoft.Data.SqlClient;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// What approval history means for <c>SocialDrafts</c>: the NO ACTION foreign key refuses a hard delete of a draft that has an
/// approval, withdrawal keeps the draft and its history, and no existing application code deletes a draft. Runs on the shared
/// isolated test database.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class PublishingDraftHistoryTests
{
    private const string DraftForeignKey = "FK_PublishApprovals_SocialDrafts_DraftId";
    private const int ReferenceConstraintViolation = 547;
    private readonly PublishingDb _db;
    public PublishingDraftHistoryTests(SqlServerDatabaseFixture fixture)
    {
        _db = new PublishingDb(fixture.ConnectionString);
    }
    [Fact]
    public async Task Delete_DraftWithAnApprovedApprovalAndItsHistory_IsRejectedAndNothingIsRemovedAsync()
    {
        ApprovedGraph graph = await _db.InsertApprovedGraphAsync();
        Dictionary<string, object?> audit = PublishingDb.AuditRow(graph.ApprovalId, graph.JobId);
        await _db.InsertAsync("PublishAuditEntries", audit);
        await AssertDeleteRejectedAsync(graph.DraftId);
        Assert.Equal(1, await _db.CountAsync("PublishApprovals", graph.ApprovalId));
        Assert.Equal(1, await _db.CountAsync("PublishJobs", graph.JobId));
        Assert.Equal(1, await _db.CountAsync("PublishEvidence", graph.EvidenceId));
        Assert.Equal(1, await _db.CountAsync("PublishAuditEntries", (Guid)audit["Id"]!));
        Assert.Equal("Approved", (string)(await _db.ColumnAsync("PublishApprovals", graph.ApprovalId, "State"))!);
    }
    [Theory]
    [InlineData("Pending")]
    [InlineData("Invalidated")]
    [InlineData("Withdrawn")]
    public async Task Delete_DraftWhoseApprovalIsInAnyState_IsRejectedAsync(string state)
    {
        (Guid approvalId, Guid draftId, Guid _) = await _db.InsertPendingApprovalAsync();
        if (state != "Pending")
        {
            string? trigger = state == "Invalidated" ? "CaptionEdited" : null;
            await _db.UpdateAsync("PublishApprovals", approvalId, "State", state, "InvalidatedTrigger", trigger, "StateChangedAtUtc", PublishingDb.Now.AddMinutes(1));
        }
        await AssertDeleteRejectedAsync(draftId);
        Assert.Equal(1, await _db.CountAsync("PublishApprovals", approvalId));
    }
    [Fact]
    public async Task Delete_DraftThatNeverHadAnApproval_IsStillAllowedAsync()
    {
        Guid draftId = await _db.InsertDraftAsync();
        int deleted = await _db.ExecuteAsync("DELETE FROM SocialDrafts WHERE Id = @id", new SqlParameter("@id", draftId));
        Assert.Equal(1, deleted);
        Assert.Equal(0, await _db.CountAsync("SocialDrafts", draftId));
    }
    [Fact]
    public async Task Delete_DraftWithPhotos_IsRejectedByThePhotoForeignKeyAlreadyBeforeAnyApprovalAsync()
    {
        Guid draftId = await _db.InsertDraftAsync();
        await using (PenguinPlankDbContext context = _db.CreateContext())
        {
            context.SocialDraftPhotos.Add(new SocialDraftPhoto
            {
                Id = Guid.NewGuid(),
                SocialDraftId = draftId,
                SortOrder = 0,
                StorageKey = $"upload-{Guid.NewGuid():N}",
                MimeType = "image/jpeg",
                SizeBytes = 100,
                Checksum = new string('c', 64),
                CreatedAtUtc = PublishingDb.Now,
                UpdatedAtUtc = PublishingDb.Now,
            });
            await context.SaveChangesAsync();
        }
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => _db.ExecuteAsync("DELETE FROM SocialDrafts WHERE Id = @id", new SqlParameter("@id", draftId)));
        Assert.Equal(ReferenceConstraintViolation, exception.Number);
        Assert.Equal(1, await _db.CountAsync("SocialDrafts", draftId));
    }
    [Fact]
    public async Task Withdraw_ApprovedApprovalWithItsJobCancelled_KeepsTheDraftAndAllHistoryAsync()
    {
        ApprovedGraph graph = await _db.InsertApprovedGraphAsync();
        Dictionary<string, object?> created = PublishingDb.AuditRow(graph.ApprovalId, graph.JobId);
        await _db.InsertAsync("PublishAuditEntries", created);
        DateTimeOffset at = PublishingDb.Now.AddMinutes(5);
        Dictionary<string, object?> withdrawn = PublishingDb.With(PublishingDb.AuditRow(graph.ApprovalId, graph.JobId), "EventType", "ApprovalWithdrawn");
        await using (SqlConnection connection = await _db.OpenAsync())
        {
            await using SqlTransaction transaction = connection.BeginTransaction();
            await PublishingDb.ExecuteAsync(connection, transaction, "UPDATE PublishApprovals SET State = 'Withdrawn', StateChangedAtUtc = @at, UpdatedAtUtc = @at WHERE Id = @id", new SqlParameter("@at", at), new SqlParameter("@id", graph.ApprovalId));
            await PublishingDb.ExecuteAsync(connection, transaction, "UPDATE PublishJobs SET Status = 'Cancelled', TerminalAtUtc = @at, UpdatedAtUtc = @at WHERE Id = @id", new SqlParameter("@at", at), new SqlParameter("@id", graph.JobId));
            await PublishingDb.InsertAsync(connection, transaction, "PublishAuditEntries", withdrawn);
            await transaction.CommitAsync();
        }
        Assert.Equal(1, await _db.CountAsync("SocialDrafts", graph.DraftId));
        Assert.Equal("Withdrawn", (string)(await _db.ColumnAsync("PublishApprovals", graph.ApprovalId, "State"))!);
        Assert.Equal("Cancelled", (string)(await _db.ColumnAsync("PublishJobs", graph.JobId, "Status"))!);
        Assert.NotNull(await _db.ColumnAsync("PublishJobs", graph.JobId, "TerminalAtUtc"));
        Assert.Equal(1, await _db.CountAsync("PublishEvidence", graph.EvidenceId));
        Assert.Equal(2, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishAuditEntries WHERE ApprovalId = @id", new SqlParameter("@id", graph.ApprovalId)));
        // The history still protects the draft, and the live-approval index no longer blocks a new approval for it.
        await AssertDeleteRejectedAsync(graph.DraftId);
        await _db.InsertAsync("PublishApprovals", PublishingDb.ApprovalRow(graph.DraftId, graph.ImageId));
        Assert.Equal(2, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishApprovals WHERE DraftId = @id", new SqlParameter("@id", graph.DraftId)));
    }
    [Fact]
    public void DraftStore_Contract_OffersNoWayToDeleteADraft()
    {
        string[] deleting = [.. typeof(ISocialDraftStore).GetMethods()
            .Select(method => method.Name)
            .Where(name => name.Contains("Delete", StringComparison.Ordinal) || (name.Contains("Remove", StringComparison.Ordinal) && !name.Contains("Photo", StringComparison.Ordinal)))];
        Assert.Empty(deleting);
    }
    private async Task AssertDeleteRejectedAsync(Guid draftId)
    {
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => _db.ExecuteAsync("DELETE FROM SocialDrafts WHERE Id = @id", new SqlParameter("@id", draftId)));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == ReferenceConstraintViolation && error.Message.Contains(DraftForeignKey, StringComparison.Ordinal));
        Assert.Equal(1, await _db.CountAsync("SocialDrafts", draftId));
        Assert.Equal(0, await _db.ScalarAsync<int>($"SELECT delete_referential_action FROM sys.foreign_keys WHERE name = '{DraftForeignKey}'"));
    }
}
