using IntegrationTests.Persistence;
using Microsoft.Data.SqlClient;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Two independent connections, each in its own transaction, race for the same unique key. The order is controlled, not timed:
/// the first inserts and keeps its transaction open, the second starts its insert, and the test waits until SQL Server reports
/// that the second session is blocked by the first (a bounded safety wait that never decides the outcome). Only then does the
/// first commit or roll back. A committed first insert makes the second fail with the unique-index error; a rolled-back first
/// insert lets the second succeed.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class PublishingConcurrencyTests
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private static readonly TimeSpan s_blockedWaitLimit = TimeSpan.FromSeconds(60);
    private readonly PublishingDb _db;
    public PublishingConcurrencyTests(SqlServerDatabaseFixture fixture)
    {
        _db = new PublishingDb(fixture.ConnectionString);
    }
    [Fact]
    public async Task Insert_TwoConnectionsApproveTheSameDraftAndPlatform_ExactlyOneSucceedsAndTheOtherViolatesTheLiveIndexAsync()
    {
        Guid draftId = await _db.InsertDraftAsync();
        Guid imageId = await _db.InsertImageAsync();
        Dictionary<string, object?> first = PublishingDb.ApprovalRow(draftId, imageId);
        Dictionary<string, object?> second = PublishingDb.ApprovalRow(draftId, imageId);
        SqlException loser = await RaceAsync("PublishApprovals", first, second, firstCommits: true) ?? throw new InvalidOperationException("The second insert should have failed.");
        AssertUniqueViolation(loser, "UX_PublishApprovals_Live");
        Assert.Equal((1, 0), (await _db.CountAsync("PublishApprovals", (Guid)first["Id"]!), await _db.CountAsync("PublishApprovals", (Guid)second["Id"]!)));
        Assert.Equal(1, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishApprovals WHERE DraftId = @id AND Platform = 'Facebook' AND State IN ('Pending', 'Approved')", new SqlParameter("@id", draftId)));
    }
    [Fact]
    public async Task Insert_FirstApprovalRollsBack_TheSecondConnectionSucceedsAsync()
    {
        Guid draftId = await _db.InsertDraftAsync();
        Guid imageId = await _db.InsertImageAsync();
        Dictionary<string, object?> first = PublishingDb.ApprovalRow(draftId, imageId);
        Dictionary<string, object?> second = PublishingDb.ApprovalRow(draftId, imageId);
        SqlException? loser = await RaceAsync("PublishApprovals", first, second, firstCommits: false);
        Assert.Null(loser);
        Assert.Equal((0, 1), (await _db.CountAsync("PublishApprovals", (Guid)first["Id"]!), await _db.CountAsync("PublishApprovals", (Guid)second["Id"]!)));
    }
    [Fact]
    public async Task Insert_TwoConnectionsCreateAJobForTheSameApproval_ExactlyOneSucceedsAndTheOtherViolatesTheUniqueIndexAsync()
    {
        (Guid approvalId, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        Dictionary<string, object?> first = PublishingDb.JobRow(approvalId);
        Dictionary<string, object?> second = PublishingDb.JobRow(approvalId);
        SqlException loser = await RaceAsync("PublishJobs", first, second, firstCommits: true) ?? throw new InvalidOperationException("The second insert should have failed.");
        AssertUniqueViolation(loser, "UX_PublishJobs_ApprovalId");
        Assert.Equal((1, 0), (await _db.CountAsync("PublishJobs", (Guid)first["Id"]!), await _db.CountAsync("PublishJobs", (Guid)second["Id"]!)));
        Assert.Equal(1, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishJobs WHERE ApprovalId = @id", new SqlParameter("@id", approvalId)));
    }
    private static void AssertUniqueViolation(SqlException exception, string indexName)
    {
        SqlError error = Assert.Single(exception.Errors.Cast<SqlError>(), candidate => candidate.Number is UniqueIndexViolation or UniqueConstraintViolation);
        Assert.Contains(indexName, error.Message, StringComparison.Ordinal);
    }
    /// <summary>
    /// Returns the exception the second insert failed with, or <see langword="null"/> when it succeeded. The first connection
    /// commits when <paramref name="firstCommits"/> is true and rolls back otherwise; the second commits only after succeeding.
    /// </summary>
    private async Task<SqlException?> RaceAsync(string table, Dictionary<string, object?> firstRow, Dictionary<string, object?> secondRow, bool firstCommits)
    {
        await using SqlConnection firstConnection = await _db.OpenAsync();
        await using SqlConnection secondConnection = await _db.OpenAsync();
        await using SqlConnection observer = await _db.OpenAsync();
        await using SqlTransaction firstTransaction = firstConnection.BeginTransaction();
        await using SqlTransaction secondTransaction = secondConnection.BeginTransaction();
        int firstSession = await ScalarAsync(firstConnection, firstTransaction, "SELECT CAST(@@SPID AS int)");
        int secondSession = await ScalarAsync(secondConnection, secondTransaction, "SELECT CAST(@@SPID AS int)");
        Assert.NotEqual(firstSession, secondSession);
        await PublishingDb.InsertAsync(firstConnection, firstTransaction, table, firstRow);
        Task secondInsert = PublishingDb.InsertAsync(secondConnection, secondTransaction, table, secondRow);
        await WaitUntilBlockedAsync(observer, secondSession, firstSession, secondInsert);
        if (firstCommits)
        {
            await firstTransaction.CommitAsync();
        }
        else
        {
            await firstTransaction.RollbackAsync();
        }
        try
        {
            await secondInsert;
        }
        catch (SqlException exception)
        {
            await secondTransaction.RollbackAsync();
            return exception;
        }
        await secondTransaction.CommitAsync();
        return null;
    }
    /// <summary>Waits until the second session is reported as blocked by the first. Bounded so a defect fails the test instead of hanging it.</summary>
    private static async Task WaitUntilBlockedAsync(SqlConnection observer, int blockedSession, int blockingSession, Task blockedInsert)
    {
        using CancellationTokenSource limit = new(s_blockedWaitLimit);
        while (true)
        {
            Assert.False(blockedInsert.IsCompleted, "The second insert finished while the first transaction was still open, so it was not blocked by the first.");
            await using SqlCommand command = new("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id = @blocked AND blocking_session_id = @blocking", observer);
            command.Parameters.AddWithValue("@blocked", blockedSession);
            command.Parameters.AddWithValue("@blocking", blockingSession);
            if (Convert.ToInt32(await command.ExecuteScalarAsync(limit.Token), System.Globalization.CultureInfo.InvariantCulture) > 0)
            {
                return;
            }
            await Task.Yield();
        }
    }
    private static async Task<int> ScalarAsync(SqlConnection connection, SqlTransaction transaction, string sql)
    {
        await using SqlCommand command = new(sql, connection, transaction);
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
