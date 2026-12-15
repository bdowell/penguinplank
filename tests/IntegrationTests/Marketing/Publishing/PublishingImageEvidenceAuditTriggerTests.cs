using IntegrationTests.Persistence;
using Microsoft.Data.SqlClient;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Trigger tests for <c>PreparedImages</c>, <c>PublishEvidence</c> and <c>PublishAuditEntries</c>, plus the transaction
/// behaviour of a trigger error (the whole transaction is rolled back).
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class PublishingImageEvidenceAuditTriggerTests
{
    private const int NoDelete = 50001;
    private const int ImmutableColumn = 50010;
    private const int WriteOnce = 50012;
    private static readonly DateTimeOffset s_later = PublishingDb.Now.AddHours(1);
    private readonly PublishingDb _db;
    public PublishingImageEvidenceAuditTriggerTests(SqlServerDatabaseFixture fixture)
    {
        _db = new PublishingDb(fixture.ConnectionString);
    }
    [Fact]
    public async Task Update_PurgedAtFromNull_IsAcceptedOnceAsync()
    {
        Guid imageId = await _db.InsertImageAsync();
        await _db.UpdateAsync("PreparedImages", imageId, "PurgedAtUtc", s_later, "UpdatedAtUtc", s_later);
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PreparedImages SET PurgedAtUtc = @at WHERE Id = @id", new SqlParameter("@at", s_later.AddDays(1)), new SqlParameter("@id", imageId));
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PreparedImages SET PurgedAtUtc = NULL WHERE Id = @id", new SqlParameter("@id", imageId));
        Assert.Equal(s_later, (DateTimeOffset)(await _db.ColumnAsync("PreparedImages", imageId, "PurgedAtUtc"))!);
    }
    [Theory]
    [InlineData("StorageKey", "other-key")]
    [InlineData("SizeBytes", 5L)]
    [InlineData("Width", 5)]
    [InlineData("Height", 5)]
    [InlineData("Sha256", "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee")]
    public async Task Update_ImmutablePreparedImageColumn_IsRefusedAsync(string column, object newValue)
    {
        Guid imageId = await _db.InsertImageAsync();
        await _db.ExpectErrorAsync(ImmutableColumn, $"UPDATE PreparedImages SET [{column}] = @value WHERE Id = @id", PublishingDb.Parameter("@value", newValue), new SqlParameter("@id", imageId));
    }
    [Fact]
    public async Task Update_ManyPreparedImagesOneViolates_RefusesAllRowsAsync()
    {
        Guid first = await _db.InsertImageAsync();
        Guid second = await _db.InsertImageAsync();
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PreparedImages SET PurgedAtUtc = @at, Width = CASE WHEN Id = @second THEN 7 ELSE Width END WHERE Id IN (@first, @second)", new SqlParameter("@at", s_later), new SqlParameter("@first", first), new SqlParameter("@second", second));
        Assert.Equal(2, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PreparedImages WHERE Id IN (@first, @second) AND PurgedAtUtc IS NULL", new SqlParameter("@first", first), new SqlParameter("@second", second)));
        Assert.Equal(2, await _db.ExecuteAsync("UPDATE PreparedImages SET PurgedAtUtc = @at WHERE Id IN (@first, @second)", new SqlParameter("@at", s_later), new SqlParameter("@first", first), new SqlParameter("@second", second)));
    }
    [Fact]
    public async Task Delete_PreparedImage_IsRefusedForOneOrManyRowsAsync()
    {
        Guid first = await _db.InsertImageAsync();
        Guid second = await _db.InsertImageAsync();
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PreparedImages WHERE Id = '{first}'");
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PreparedImages WHERE Id IN ('{first}', '{second}')");
        Assert.Equal(2, await _db.CountAsync("PreparedImages", first, second));
    }
    [Fact]
    public async Task Update_EvidencePublicationFields_AreSetOnceThenRefusedAsync()
    {
        ApprovedGraph graph = await _db.InsertApprovedGraphAsync();
        await _db.UpdateAsync("PublishEvidence", graph.EvidenceId, "RemotePublicationId", "pub-1", "PublishedAtUtc", s_later);
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishEvidence SET RemotePublicationId = N'pub-2' WHERE Id = @id", new SqlParameter("@id", graph.EvidenceId));
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishEvidence SET RemotePublicationId = N'PUB-1' WHERE Id = @id", new SqlParameter("@id", graph.EvidenceId));
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishEvidence SET RemotePublicationId = NULL, PublishedAtUtc = NULL WHERE Id = @id", new SqlParameter("@id", graph.EvidenceId));
        await _db.ExpectErrorAsync(WriteOnce, "UPDATE PublishEvidence SET PublishedAtUtc = @at WHERE Id = @id", new SqlParameter("@at", s_later.AddDays(1)), new SqlParameter("@id", graph.EvidenceId));
    }
    [Theory]
    [InlineData("ImageSha256", "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff")]
    [InlineData("ApprovedContentHash", "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff")]
    [InlineData("ImageWidth", 10)]
    [InlineData("ImageHeight", 10)]
    [InlineData("ImageSizeBytes", 10L)]
    public async Task Update_EvidenceImageColumns_AreRefusedAsync(string column, object newValue)
    {
        ApprovedGraph graph = await _db.InsertApprovedGraphAsync();
        await _db.ExpectErrorAsync(ImmutableColumn, $"UPDATE PublishEvidence SET [{column}] = @value WHERE Id = @id", PublishingDb.Parameter("@value", newValue), new SqlParameter("@id", graph.EvidenceId));
    }
    [Fact]
    public async Task Update_EvidenceApprovalId_IsRefusedAsync()
    {
        ApprovedGraph graph = await _db.InsertApprovedGraphAsync();
        (Guid otherApproval, Guid _, Guid _) = await _db.InsertPendingApprovalAsync();
        await _db.ExpectErrorAsync(ImmutableColumn, "UPDATE PublishEvidence SET ApprovalId = @other WHERE Id = @id", new SqlParameter("@other", otherApproval), new SqlParameter("@id", graph.EvidenceId));
    }
    [Fact]
    public async Task Update_ManyEvidenceOneViolates_RefusesAllRowsAsync()
    {
        ApprovedGraph first = await _db.InsertApprovedGraphAsync();
        ApprovedGraph second = await _db.InsertApprovedGraphAsync();
        await _db.ExpectErrorAsync(
            ImmutableColumn,
            "UPDATE PublishEvidence SET RemotePublicationId = N'pub', PublishedAtUtc = @at, ImageWidth = CASE WHEN Id = @second THEN 9 ELSE ImageWidth END WHERE Id IN (@first, @second)",
            new SqlParameter("@at", s_later),
            new SqlParameter("@first", first.EvidenceId),
            new SqlParameter("@second", second.EvidenceId));
        Assert.Equal(2, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishEvidence WHERE Id IN (@first, @second) AND RemotePublicationId IS NULL", new SqlParameter("@first", first.EvidenceId), new SqlParameter("@second", second.EvidenceId)));
    }
    [Fact]
    public async Task Delete_Evidence_IsRefusedForOneOrManyRowsAsync()
    {
        ApprovedGraph first = await _db.InsertApprovedGraphAsync();
        ApprovedGraph second = await _db.InsertApprovedGraphAsync();
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishEvidence WHERE Id = '{first.EvidenceId}'");
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishEvidence WHERE Id IN ('{first.EvidenceId}', '{second.EvidenceId}')");
        Assert.Equal(2, await _db.CountAsync("PublishEvidence", first.EvidenceId, second.EvidenceId));
    }
    [Fact]
    public async Task Update_PublishAuditEntry_IsRefusedForOneOrManyRowsAndTheRowIsUnchangedAsync()
    {
        Dictionary<string, object?> first = PublishingDb.AuditRow();
        Dictionary<string, object?> second = PublishingDb.AuditRow();
        await _db.InsertManyAsync("PublishAuditEntries", [first, second]);
        await _db.ExpectErrorAsync(NoDelete, "UPDATE PublishAuditEntries SET DetailRedacted = N'tampered' WHERE Id = @id", new SqlParameter("@id", (Guid)first["Id"]!));
        await _db.ExpectErrorAsync(NoDelete, "UPDATE PublishAuditEntries SET DetailRedacted = N'tampered' WHERE Id IN (@a, @b)", new SqlParameter("@a", (Guid)first["Id"]!), new SqlParameter("@b", (Guid)second["Id"]!));
        Assert.Equal("detail", (string)(await _db.ColumnAsync("PublishAuditEntries", (Guid)first["Id"]!, "DetailRedacted"))!);
    }
    [Fact]
    public async Task Delete_PublishAuditEntry_IsRefusedForOneOrManyRowsAsync()
    {
        Dictionary<string, object?> first = PublishingDb.AuditRow();
        Dictionary<string, object?> second = PublishingDb.AuditRow();
        await _db.InsertManyAsync("PublishAuditEntries", [first, second]);
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishAuditEntries WHERE Id = '{first["Id"]}'");
        await _db.ExpectErrorAsync(NoDelete, $"DELETE FROM PublishAuditEntries WHERE Id IN ('{first["Id"]}', '{second["Id"]}')");
        Assert.Equal(2, await _db.CountAsync("PublishAuditEntries", (Guid)first["Id"]!, (Guid)second["Id"]!));
    }
    [Fact]
    public async Task Insert_AuditEntryWithNullApprovalAndJob_IsAcceptedAsync()
    {
        Dictionary<string, object?> row = PublishingDb.AuditRow();
        await _db.InsertAsync("PublishAuditEntries", row);
        Assert.Equal(1, await _db.CountAsync("PublishAuditEntries", (Guid)row["Id"]!));
    }
    [Fact]
    public async Task RejectedWrite_InsideATransaction_RollsBackTheWholeTransactionAndTheConnectionStaysUsableAsync()
    {
        Dictionary<string, object?> earlierImage = PublishingDb.ImageRow();
        Guid existingImage = await _db.InsertImageAsync();
        await using SqlConnection connection = await _db.OpenAsync();
        await using SqlTransaction transaction = connection.BeginTransaction();
        await PublishingDb.InsertAsync(connection, transaction, "PreparedImages", earlierImage);
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => PublishingDb.ExecuteAsync(connection, transaction, "UPDATE PreparedImages SET Width = 3 WHERE Id = @id", new SqlParameter("@id", existingImage)));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == ImmutableColumn);
        // XACT_ABORT is on inside a trigger: the transaction is already rolled back on the server.
        Assert.Equal(0, await PublishingDb.ExecuteScalarAsync<int>(connection, "SELECT @@TRANCOUNT"));
        Assert.Equal(0, await _db.CountAsync("PreparedImages", (Guid)earlierImage["Id"]!));
        Assert.Equal(1, await PublishingDb.ExecuteScalarAsync<int>(connection, "SELECT 1"));
    }
}
