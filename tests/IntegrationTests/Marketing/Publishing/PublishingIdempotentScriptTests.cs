using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// The idempotent script that <c>deploy/Apply-Migrations.ps1</c> applies (<c>dotnet ef migrations script --idempotent</c>) is
/// generated here through the same EF Core API the tool calls, and applied only to isolated test databases: it must apply
/// cleanly to a database at the previous migration and change nothing on a database that already has the migration.
/// </summary>
public sealed class PublishingIdempotentScriptTests
{
    private const string PreviousMigration = "20261212155008_AddSocialDrafts";
    private const string PublishingMigration = "20261215170323_AddSocialPublishing";
    private const string HistorySql = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId";
    [Fact]
    public async Task IdempotentScript_FromThePreviousMigration_AppliesCleanlyAndMatchesWhatTheMigratorBuildsAsync()
    {
        await using IsolatedDatabase scripted = await IsolatedDatabase.CreateAsync();
        await using IsolatedDatabase migrated = await IsolatedDatabase.CreateAsync();
        string script = await MigrateToPreviousAndGenerateAsync(scripted.Db);
        Assert.Contains(PublishingMigration, script, StringComparison.Ordinal);
        Assert.DoesNotContain(PreviousMigration, script, StringComparison.Ordinal);
        await using (SqlConnection connection = await scripted.Db.OpenAsync())
        {
            await SqlScriptRunner.ExecuteScriptAsync(connection, script);
        }
        await using (PenguinPlankDbContext context = migrated.Db.CreateContext())
        {
            await context.GetService<IMigrator>().MigrateAsync(PublishingMigration);
        }
        Assert.Equal(await migrated.Db.StringsAsync(HistorySql), await scripted.Db.StringsAsync(HistorySql));
        Assert.Equal(await PublishingMigrationTests.ListObjectsAsync(migrated.Db), await PublishingMigrationTests.ListObjectsAsync(scripted.Db));
        Assert.Equal(8, await scripted.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM sys.tables WHERE name IN ({PublishingMigrationTests.NewTableList})"));
        Assert.Equal(13, await scripted.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM sys.triggers WHERE parent_id IN (SELECT object_id FROM sys.tables WHERE name IN ({PublishingMigrationTests.NewTableList}))"));
        await using PenguinPlankDbContext verify = scripted.Db.CreateContext();
        Assert.False(verify.Database.HasPendingModelChanges());
        Assert.Empty(await verify.Database.GetPendingMigrationsAsync());
    }
    [Fact]
    public async Task IdempotentScript_RunTwiceOnTheSameDatabase_IsANoOpTheSecondTimeAsync()
    {
        await using IsolatedDatabase scripted = await IsolatedDatabase.CreateAsync();
        string script = await MigrateToPreviousAndGenerateAsync(scripted.Db);
        await using SqlConnection connection = await scripted.Db.OpenAsync();
        await SqlScriptRunner.ExecuteScriptAsync(connection, script);
        (Guid approvalId, Guid _, Guid _) = await scripted.Db.InsertPendingApprovalAsync();
        List<string> objects = await PublishingMigrationTests.ListObjectsAsync(scripted.Db);
        List<string> history = await scripted.Db.StringsAsync(HistorySql);
        await SqlScriptRunner.ExecuteScriptAsync(connection, script);
        Assert.Equal(objects, await PublishingMigrationTests.ListObjectsAsync(scripted.Db));
        Assert.Equal(history, await scripted.Db.StringsAsync(HistorySql));
        Assert.Equal(1, await scripted.Db.CountAsync("PublishApprovals", approvalId));
    }
    [Fact]
    public async Task IdempotentScript_OnADatabaseAlreadyAtTheMigration_ChangesNothingAndKeepsItsRowsAsync()
    {
        await using IsolatedDatabase database = await IsolatedDatabase.CreateAsync();
        string script;
        await using (PenguinPlankDbContext context = database.Db.CreateContext())
        {
            IMigrator migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(PublishingMigration);
            script = migrator.GenerateScript(PreviousMigration, PublishingMigration, MigrationsSqlGenerationOptions.Idempotent);
        }
        ApprovedGraph graph = await database.Db.InsertApprovedGraphAsync();
        List<string> objects = await PublishingMigrationTests.ListObjectsAsync(database.Db);
        List<string> history = await database.Db.StringsAsync(HistorySql);
        await using (SqlConnection connection = await database.Db.OpenAsync())
        {
            await SqlScriptRunner.ExecuteScriptAsync(connection, script);
        }
        Assert.Equal(objects, await PublishingMigrationTests.ListObjectsAsync(database.Db));
        Assert.Equal(history, await database.Db.StringsAsync(HistorySql));
        Assert.Equal(1, await database.Db.CountAsync("PublishApprovals", graph.ApprovalId));
        Assert.Equal(1, await database.Db.CountAsync("PublishJobs", graph.JobId));
    }
    [Fact]
    public async Task FullHistoryIdempotentScript_OnADatabaseAtThePreviousMigration_AddsOnlyThePublishingMigrationAsync()
    {
        await using IsolatedDatabase database = await IsolatedDatabase.CreateAsync();
        string script;
        await using (PenguinPlankDbContext context = database.Db.CreateContext())
        {
            IMigrator migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(PreviousMigration);
            script = migrator.GenerateScript(null, null, MigrationsSqlGenerationOptions.Idempotent);
        }
        List<string> historyBefore = await database.Db.StringsAsync(HistorySql);
        List<string> objectsBefore = await PublishingMigrationTests.ListObjectsAsync(database.Db);
        await using (SqlConnection connection = await database.Db.OpenAsync())
        {
            await SqlScriptRunner.ExecuteScriptAsync(connection, script);
        }
        Assert.Equal([.. historyBefore, PublishingMigration], await database.Db.StringsAsync(HistorySql));
        Assert.Empty(objectsBefore.Except(await PublishingMigrationTests.ListObjectsAsync(database.Db)));
        Assert.Equal(8, await database.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM sys.tables WHERE name IN ({PublishingMigrationTests.NewTableList})"));
    }
    [Fact]
    public async Task IdempotentScript_IsGuardedByTheNewMigrationIdAndContainsNoDropAlterTableOrTruncateAsync()
    {
        await using IsolatedDatabase database = await IsolatedDatabase.CreateAsync();
        await using PenguinPlankDbContext context = database.Db.CreateContext();
        string script = context.GetService<IMigrator>().GenerateScript(PreviousMigration, PublishingMigration, MigrationsSqlGenerationOptions.Idempotent);
        Assert.Contains($"WHERE [MigrationId] = N'{PublishingMigration}'", script, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP ", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ALTER TABLE", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TRUNCATE", script, StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public async Task ReviewScripts_InTheDocsFolder_MatchTheMigrationAsGeneratedAsync()
    {
        await using IsolatedDatabase database = await IsolatedDatabase.CreateAsync();
        await using PenguinPlankDbContext context = database.Db.CreateContext();
        IMigrator migrator = context.GetService<IMigrator>();
        string docs = Path.Combine(SqlScriptRunner.FindRepositoryRoot(), "docs");
        Assert.Equal(
            Normalize(migrator.GenerateScript(PreviousMigration, PublishingMigration)),
            Normalize(await File.ReadAllTextAsync(Path.Combine(docs, "social-publishing-migration.sql"))));
        Assert.Equal(
            Normalize(migrator.GenerateScript(PreviousMigration, PublishingMigration, MigrationsSqlGenerationOptions.Idempotent)),
            Normalize(await File.ReadAllTextAsync(Path.Combine(docs, "social-publishing-migration-idempotent.sql"))));
    }
    private static string Normalize(string script) => string.Join('\n', script.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(line => line.TrimEnd())).Trim();
    /// <summary>Migrates the database to the previous migration and returns the scoped idempotent script.</summary>
    private static async Task<string> MigrateToPreviousAndGenerateAsync(PublishingDb target)
    {
        await using PenguinPlankDbContext context = target.CreateContext();
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        return migrator.GenerateScript(PreviousMigration, PublishingMigration, MigrationsSqlGenerationOptions.Idempotent);
    }
}
