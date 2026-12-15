using IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PenguinPlank.Infrastructure.Persistence;
using Xunit.Abstractions;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Principal checks on an isolated database. The real <c>deploy/sql/01-create-migration-principal.sql</c> and
/// <c>02-create-runtime-principal.sql</c> scripts run against it with a temporary login (dropped afterwards), the same way
/// <c>RuntimePrincipalGrantsTests</c> does. The connection acts as the principal with <c>EXECUTE AS USER</c>, so the
/// instance needs no mixed-mode authentication. Nothing here touches any other database.
/// </summary>
public sealed class PublishingPrincipalTests
{
    private const string PreviousMigration = "20261212155008_AddSocialDrafts";
    private const string PublishingMigration = "20261215170323_AddSocialPublishing";
    private static string ServerConnectionString { get; } =
        new SqlConnectionStringBuilder(SqlServerTestEnvironment.ServerConnectionString) { Pooling = false }.ConnectionString;
    private readonly ITestOutputHelper _output;
    public PublishingPrincipalTests(ITestOutputHelper output)
    {
        _output = output;
    }
    [Fact]
    public async Task MigrationPrincipal_AppliesTheMigrationScript_CreatesTheTablesTriggersAndTheDraftForeignKeyAsync()
    {
        await using IsolatedDatabase database = await IsolatedDatabase.CreateAsync();
        await using (PenguinPlankDbContext context = database.Db.CreateContext())
        {
            await context.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }
        string loginName = NewLoginName();
        string script = await File.ReadAllTextAsync(Path.Combine(SqlScriptRunner.FindRepositoryRoot(), "docs", "social-publishing-migration.sql"));
        await using SqlConnection admin = new(ServerConnectionString);
        await admin.OpenAsync();
        try
        {
            await SqlScriptRunner.RunDeployScriptAsync(admin, "01-create-migration-principal.sql", database.Name, loginName, NewPassword());
            Assert.Equal(["db_datareader", "db_datawriter", "db_ddladmin"], await RolesAsync(database.Db, loginName));
            await using SqlConnection migrator = new(ServerConnectionString);
            await migrator.OpenAsync();
            await PublishingDb.ExecuteAsync(migrator, null, $"USE [{database.Name}]; EXECUTE AS USER = N'{loginName}';");
            Assert.Equal(loginName, await PublishingDb.ExecuteScalarAsync<string>(migrator, "SELECT USER_NAME()"));
            Assert.Equal(0, await PublishingDb.ExecuteScalarAsync<int>(migrator, "SELECT IS_ROLEMEMBER(N'db_owner')"));
            await SqlScriptRunner.ExecuteScriptAsync(migrator, script);
            Assert.Equal(1, await database.Db.ScalarAsync<int>("SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId = @id", new SqlParameter("@id", PublishingMigration)));
            Assert.Equal(8, await database.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM sys.tables WHERE name IN ({PublishingMigrationTests.NewTableList})"));
            Assert.Equal(13, await database.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM sys.triggers WHERE parent_id IN (SELECT object_id FROM sys.tables WHERE name IN ({PublishingMigrationTests.NewTableList})) AND is_disabled = 0"));
            Assert.Equal(1, await database.Db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM sys.foreign_keys WHERE name = N'FK_PublishApprovals_SocialDrafts_DraftId' AND referenced_object_id = OBJECT_ID(N'dbo.SocialDrafts') AND parent_object_id = OBJECT_ID(N'dbo.PublishApprovals')"));
            await using PenguinPlankDbContext verify = database.Db.CreateContext();
            Assert.False(verify.Database.HasPendingModelChanges());
        }
        finally
        {
            await DropLoginAsync(admin, loginName);
        }
    }
    [Fact]
    public async Task RuntimePrincipal_CannotCreateAlterOrDropTheNewObjectsAsync()
    {
        await using IsolatedDatabase database = await IsolatedDatabase.CreateAsync();
        await using (PenguinPlankDbContext context = database.Db.CreateContext())
        {
            await context.Database.MigrateAsync();
        }
        string loginName = NewLoginName();
        List<string> objectsBefore = await PublishingMigrationTests.ListObjectsAsync(database.Db);
        await using SqlConnection admin = new(ServerConnectionString);
        await admin.OpenAsync();
        try
        {
            await SqlScriptRunner.RunDeployScriptAsync(admin, "02-create-runtime-principal.sql", database.Name, loginName, NewPassword());
            await using SqlConnection runtime = new(ServerConnectionString);
            await runtime.OpenAsync();
            await PublishingDb.ExecuteAsync(runtime, null, $"USE [{database.Name}]; EXECUTE AS USER = N'{loginName}';");
            string[] refused =
            [
                "CREATE TABLE dbo.RogueTable (Id int NOT NULL)",
                "ALTER TABLE dbo.PublishApprovals ADD RogueColumn int NULL",
                "ALTER TABLE dbo.PublishJobs NOCHECK CONSTRAINT ALL",
                "ALTER TABLE dbo.PublishApprovals DROP CONSTRAINT FK_PublishApprovals_SocialDrafts_DraftId",
                "DROP TABLE dbo.PublishAuditEntries",
                "TRUNCATE TABLE dbo.PublishAuditEntries",
                "CREATE TRIGGER dbo.TR_Rogue ON dbo.PublishJobs AFTER INSERT AS SET NOCOUNT ON;",
                "DROP TRIGGER dbo.TR_PublishApprovals_Guard",
                "DISABLE TRIGGER dbo.TR_PublishApprovals_Guard ON dbo.PublishApprovals",
                "DISABLE TRIGGER ALL ON dbo.PublishAuditEntries",
                "CREATE INDEX IX_Rogue ON dbo.PublishJobs (Status)",
                "DROP INDEX UX_PublishJobs_ApprovalId ON dbo.PublishJobs",
            ];
            foreach (string statement in refused)
            {
                SqlException exception = await Assert.ThrowsAsync<SqlException>(() => PublishingDb.ExecuteAsync(runtime, null, statement));
                _output.WriteLine($"{exception.Number}: {statement}");
            }
        }
        finally
        {
            await DropLoginAsync(admin, loginName);
        }
        Assert.Equal(objectsBefore, await PublishingMigrationTests.ListObjectsAsync(database.Db));
        Assert.Equal(13, await database.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM sys.triggers WHERE parent_id IN (SELECT object_id FROM sys.tables WHERE name IN ({PublishingMigrationTests.NewTableList})) AND is_disabled = 0"));
        Assert.Equal(0, await database.Db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE name = N'RogueColumn'"));
    }
    private static string NewLoginName() => $"pp_test_{Guid.NewGuid():N}"[..28];
    private static string NewPassword() => $"Pp!{Guid.NewGuid():N}aA1";
    private static async Task DropLoginAsync(SqlConnection admin, string loginName) =>
        await PublishingDb.ExecuteAsync(admin, null, $"USE [master]; IF SUSER_ID(N'{loginName}') IS NOT NULL DROP LOGIN [{loginName}];");
    private static async Task<List<string>> RolesAsync(PublishingDb db, string userName) =>
        [.. (await db.StringsAsync(
            "SELECT r.name FROM sys.database_role_members m JOIN sys.database_principals r ON r.principal_id = m.role_principal_id JOIN sys.database_principals u ON u.principal_id = m.member_principal_id WHERE u.name = @name ORDER BY r.name",
            new SqlParameter("@name", userName)))];
}
