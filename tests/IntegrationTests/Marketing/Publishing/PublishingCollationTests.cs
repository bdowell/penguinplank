using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Destinations, remote ids, storage keys, hashes and enum names compare ordinally whatever the database default collation is.
/// The database here is created with an explicitly case-insensitive default, so a column that silently followed the default
/// would merge values that differ only by case.
/// </summary>
public sealed class PublishingCollationTests
{
    private const string CaseInsensitiveDefault = "Latin1_General_CI_AS";
    private const string OrdinalCollation = "Latin1_General_100_BIN2";
    [Fact]
    public async Task Collation_OrdinalColumnsInACaseInsensitiveDatabase_DoNotFollowTheDatabaseDefaultAsync()
    {
        await using IsolatedDatabase database = await IsolatedDatabase.CreateAsync(CaseInsensitiveDefault);
        await using (PenguinPlankDbContext context = database.Db.CreateContext())
        {
            await context.Database.MigrateAsync();
        }
        Assert.Equal(CaseInsensitiveDefault, await database.Db.ScalarAsync<string>("SELECT CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS nvarchar(128))"));
        string[] columns =
        [
            "PublishAttempts.Destination", "PublishAttempts.Outcome", "PublishAttempts.RemotePostId", "PublishJobs.Status", "PublishJobs.RemoteContainerId",
            "PublishApprovals.Platform", "PublishApprovals.State", "PublishApprovals.SchedulingZoneId", "PublishApprovals.ContentHash",
            "PreparedImages.StorageKey", "PreparedImages.Sha256", "PublishEvidence.RemotePublicationId", "MetaConnections.PageId", "MetaConnections.InstagramAccountId",
        ];
        foreach (string column in columns)
        {
            string[] parts = column.Split('.');
            string collation = await database.Db.ScalarAsync<string>(
                "SELECT c.collation_name FROM sys.columns c WHERE c.object_id = OBJECT_ID(@table) AND c.name = @column",
                new SqlParameter("@table", $"dbo.{parts[0]}"),
                new SqlParameter("@column", parts[1]));
            Assert.Equal(OrdinalCollation, collation);
            Assert.NotEqual(CaseInsensitiveDefault, collation);
        }
        (Guid approvalId, Guid _, Guid _) = await database.Db.InsertPendingApprovalAsync();
        Guid jobId = await database.Db.InsertJobAsync(approvalId);
        await database.Db.InsertAttemptAsync(jobId, "AttemptNumber", 1, "FencingToken", 1L, "Destination", "dest-A");
        await database.Db.InsertAttemptAsync(jobId, "AttemptNumber", 2, "FencingToken", 2L, "Destination", "DEST-A");
        Assert.Equal(1, await CountDestinationAsync(database.Db, jobId, "dest-A"));
        Assert.Equal(1, await CountDestinationAsync(database.Db, jobId, "DEST-A"));
        Assert.Equal(0, await CountDestinationAsync(database.Db, jobId, "Dest-a"));
        Assert.Equal(2, await database.Db.ScalarAsync<int>("SELECT COUNT(DISTINCT Destination) FROM PublishAttempts WHERE JobId = @job", new SqlParameter("@job", jobId)));
        // The same filter forced to the database default does merge the two values, so the test would notice a column that followed the default.
        Assert.Equal(2, await database.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM PublishAttempts WHERE JobId = @job AND Destination COLLATE {CaseInsensitiveDefault} = N'dest-a'", new SqlParameter("@job", jobId)));
        // A unique index over an ordinal column keeps case variants apart too (image storage keys).
        await database.Db.InsertImageAsync("StorageKey", "Key-Case");
        await database.Db.InsertImageAsync("StorageKey", "key-case");
        await Assert.ThrowsAsync<SqlException>(() => database.Db.InsertImageAsync("StorageKey", "key-case"));
    }
    private static Task<int> CountDestinationAsync(PublishingDb db, Guid jobId, string destination) =>
        db.ScalarAsync<int>("SELECT COUNT(*) FROM PublishAttempts WHERE JobId = @job AND Destination = @destination", new SqlParameter("@job", jobId), new SqlParameter("@destination", destination));
}
