using IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Migrations;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Migration tests for <c>AddSocialPublishing</c> against an isolated database created for each test: the Up operations,
/// that no existing object changes, the single Down guard (error 50020) for each of the eight tables, a clean Down on empty
/// tables and re-applying Up afterwards. Each test owns its database, so nothing here touches any other database.
/// </summary>
public sealed class PublishingMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261212155008_AddSocialDrafts";
    private const string PublishingMigration = "20261215170323_AddSocialPublishing";
    internal const string ObjectsSql = "SELECT CAST(o.type AS nvarchar(10)) COLLATE DATABASE_DEFAULT + N'|' + CAST(o.name AS nvarchar(256)) COLLATE DATABASE_DEFAULT FROM sys.objects o WHERE o.is_ms_shipped = 0 ORDER BY 1";
    private readonly string _databaseName = $"PenguinPlank_PublishingMigration_{Guid.NewGuid():N}";
    private PublishingDb _db = null!;
    public async Task InitializeAsync()
    {
        await using SqlConnection connection = new(SqlServerTestEnvironment.ServerConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new($"CREATE DATABASE [{_databaseName}]", connection);
        await command.ExecuteNonQueryAsync();
        _db = new PublishingDb(SqlServerTestEnvironment.ForDatabase(SqlServerTestEnvironment.ServerConnectionString, _databaseName));
    }
    public async Task DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        await using SqlConnection connection = new(SqlServerTestEnvironment.ServerConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new(
            $"IF DB_ID(N'{_databaseName}') IS NOT NULL BEGIN ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]; END",
            connection);
        await command.ExecuteNonQueryAsync();
    }
    [Fact]
    public void Up_OnlyCreatesTheEightTablesTheirIndexesAndTheTriggers()
    {
        Migration migration = new AddSocialPublishing();
        Assert.All(migration.UpOperations, operation => Assert.True(operation is CreateTableOperation or CreateIndexOperation or SqlOperation, operation.GetType().Name));
        CreateTableOperation[] tables = [.. migration.UpOperations.OfType<CreateTableOperation>()];
        Assert.Equal([.. PublishingSchemaTests.NewTables.Order(StringComparer.Ordinal)], [.. tables.Select(table => table.Name).Order(StringComparer.Ordinal)]);
        string[] allowedParents = [.. PublishingSchemaTests.NewTables, "SocialDrafts"];
        Assert.All(tables.SelectMany(table => table.ForeignKeys), foreignKey => Assert.Contains(foreignKey.PrincipalTable, allowedParents));
        Assert.All(tables.SelectMany(table => table.ForeignKeys), foreignKey => Assert.Equal(ReferentialAction.Restrict, foreignKey.OnDelete));
        CreateIndexOperation[] indexes = [.. migration.UpOperations.OfType<CreateIndexOperation>()];
        Assert.Equal(19, indexes.Length);
        Assert.All(indexes, index => Assert.Contains(index.Table, PublishingSchemaTests.NewTables));
        SqlOperation[] sql = [.. migration.UpOperations.OfType<SqlOperation>()];
        Assert.Equal(13, sql.Length);
        Assert.All(sql, operation => Assert.StartsWith("EXEC(N'CREATE TRIGGER", operation.Sql, StringComparison.Ordinal));
    }
    [Fact]
    public void Down_StartsWithTheSingleGuardThenDropsOnlyTheNewTriggersAndTables()
    {
        Migration migration = new AddSocialPublishing();
        IReadOnlyList<MigrationOperation> operations = migration.DownOperations;
        SqlOperation guard = Assert.IsType<SqlOperation>(operations[0]);
        Assert.Contains("THROW 50020", guard.Sql, StringComparison.Ordinal);
        foreach (string table in PublishingSchemaTests.NewTables)
        {
            Assert.Contains($"[dbo].[{table}]", guard.Sql, StringComparison.Ordinal);
        }
        Assert.Equal(1 + 13 + 8, operations.Count);
        Assert.All(operations.Skip(1).Take(13), operation => Assert.StartsWith("DROP TRIGGER IF EXISTS", Assert.IsType<SqlOperation>(operation).Sql, StringComparison.Ordinal));
        Assert.All(operations.Skip(14), operation => Assert.IsType<DropTableOperation>(operation));
        Assert.Equal(
            [.. PublishingSchemaTests.NewTables.Order(StringComparer.Ordinal)],
            [.. operations.OfType<DropTableOperation>().Select(drop => drop.Name).Order(StringComparer.Ordinal)]);
    }
    [Fact]
    public async Task Migrate_ModelSnapshotHasNoPendingChangesAsync()
    {
        await using PenguinPlankDbContext context = _db.CreateContext();
        await context.GetService<IMigrator>().MigrateAsync(PublishingMigration);
        Assert.False(context.Database.HasPendingModelChanges());
    }
    [Fact]
    public async Task Up_ChangesNoExistingObjectAndCreatesTheNewOnesAsync()
    {
        await using PenguinPlankDbContext context = _db.CreateContext();
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        List<string> before = await ObjectsAsync();
        List<string> existingColumns = await _db.StringsAsync(ExistingSchemaSql);
        await migrator.MigrateAsync(PublishingMigration);
        List<string> after = await ObjectsAsync();
        Assert.Empty(before.Except(after));
        Assert.Equal(existingColumns, await _db.StringsAsync(ExistingSchemaSql));
        string[] added = [.. after.Except(before)];
        Assert.Equal(8, added.Count(item => item.StartsWith("U |", StringComparison.Ordinal)));
        Assert.Equal(13, added.Count(item => item.StartsWith("TR|", StringComparison.Ordinal)));
        Assert.Equal(9, added.Count(item => item.StartsWith("F |", StringComparison.Ordinal)));
        Assert.Equal(56, added.Count(item => item.StartsWith("C |", StringComparison.Ordinal)));
    }
    [Fact]
    public async Task Down_EmptyTables_RemovesExactlyTheNewObjectsAndUpCanBeReappliedAsync()
    {
        await using PenguinPlankDbContext context = _db.CreateContext();
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        List<string> baseline = await ObjectsAsync();
        List<string> baselineSchema = await _db.StringsAsync(ExistingSchemaSql);
        await migrator.MigrateAsync(PublishingMigration);
        List<string> applied = await ObjectsAsync();
        await migrator.MigrateAsync(PreviousMigration);
        Assert.Equal(baseline, await ObjectsAsync());
        Assert.Equal(baselineSchema, await _db.StringsAsync(ExistingSchemaSql));
        Assert.Equal(0, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId = @id", new SqlParameter("@id", PublishingMigration)));
        await migrator.MigrateAsync(PublishingMigration);
        Assert.Equal(applied, await ObjectsAsync());
    }
    [Theory]
    [MemberData(nameof(NewTableNames))]
    public async Task Down_OneRowInOnlyThisNewTable_ThrowsTheGuardErrorAndDropsNothingAsync(string table)
    {
        await using PenguinPlankDbContext context = _db.CreateContext();
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PublishingMigration);
        List<string> applied = await ObjectsAsync();
        // The foreign keys of the table under test are disabled so its row needs no parent rows: every other new table
        // stays empty and the guard has exactly one row to find.
        foreach (string foreignKey in await _db.StringsAsync("SELECT name FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(@table)", new SqlParameter("@table", $"dbo.{table}")))
        {
            await _db.ExecuteAsync($"ALTER TABLE [dbo].[{table}] NOCHECK CONSTRAINT [{foreignKey}]");
        }
        await _db.InsertAsync(table, RowFor(table));
        Assert.Equal(1, await TotalNewRowsAsync());
        Exception exception = await Assert.ThrowsAnyAsync<Exception>(() => migrator.MigrateAsync(PreviousMigration));
        SqlException sqlException = Assert.IsType<SqlException>(FindSqlException(exception));
        Assert.Contains(sqlException.Errors.Cast<SqlError>(), error => error.Number == 50020);
        Assert.Equal(applied, await ObjectsAsync());
        Assert.Equal(1, await TotalNewRowsAsync());
        Assert.Equal(1, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId = @id", new SqlParameter("@id", PublishingMigration)));
    }
    [Fact]
    public async Task DownScript_RunManuallyWithARowPresent_RollsBackAndLeavesNoOpenTransactionAsync()
    {
        await using PenguinPlankDbContext context = _db.CreateContext();
        await context.GetService<IMigrator>().MigrateAsync(PublishingMigration);
        await _db.InsertAsync("PreparedImages", PublishingDb.ImageRow());
        List<string> applied = await ObjectsAsync();
        string script = await File.ReadAllTextAsync(Path.Combine(SqlScriptRunner.FindRepositoryRoot(), "docs", "social-publishing-migration-down.sql"));
        await using SqlConnection session = await _db.OpenAsync();
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => SqlScriptRunner.ExecuteScriptAsync(session, script));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == 50020);
        Assert.Equal(0, await PublishingDb.ExecuteScalarAsync<int>(session, "SELECT @@TRANCOUNT"));
        Assert.Equal(applied, await ObjectsAsync());
        Assert.Equal(1, await _db.ScalarAsync<int>("SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId = @id", new SqlParameter("@id", PublishingMigration)));
        Assert.Equal(1, await TotalNewRowsAsync());
    }
    public static TheoryData<string> NewTableNames() => [.. PublishingSchemaTests.NewTables];
    internal const string NewTableList = "'PreparedImages','MetaConnections','PublishApprovals','PublishJobs','PublishAttempts','PublishEvidence','DeliveryLinks','PublishAuditEntries'";
    private const string ExistingSchemaSql =
        "SELECT CAST(t.name AS nvarchar(256)) COLLATE DATABASE_DEFAULT + N'.' + CAST(c.name AS nvarchar(256)) COLLATE DATABASE_DEFAULT + N'|' + CAST(ty.name AS nvarchar(64)) COLLATE DATABASE_DEFAULT + N'|' + CAST(c.max_length AS nvarchar(10)) + N'|' + CAST(c.is_nullable AS nvarchar(1)) + N'|' + ISNULL(CAST(c.collation_name AS nvarchar(128)) COLLATE DATABASE_DEFAULT, N'-') " +
        "FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id JOIN sys.types ty ON ty.user_type_id = c.user_type_id " +
        "WHERE t.is_ms_shipped = 0 AND t.name NOT IN (" + NewTableList + ") " +
        "UNION ALL SELECT N'index ' + CAST(t.name AS nvarchar(256)) COLLATE DATABASE_DEFAULT + N'.' + CAST(i.name AS nvarchar(256)) COLLATE DATABASE_DEFAULT + N'|' + CAST(i.is_unique AS nvarchar(1)) + N'|' + ISNULL(CAST(i.filter_definition AS nvarchar(max)) COLLATE DATABASE_DEFAULT, N'-') " +
        "FROM sys.indexes i JOIN sys.tables t ON t.object_id = i.object_id WHERE t.name NOT IN (" + NewTableList + ") AND i.name IS NOT NULL " +
        "UNION ALL SELECT N'check ' + CAST(name AS nvarchar(256)) COLLATE DATABASE_DEFAULT + N'|' + CAST(definition AS nvarchar(max)) COLLATE DATABASE_DEFAULT FROM sys.check_constraints WHERE parent_object_id NOT IN (SELECT object_id FROM sys.tables WHERE name IN (" + NewTableList + "))";
    /// <summary>Lists every user object. System-generated default-constraint names carry a random suffix, which is stripped.</summary>
    private Task<List<string>> ObjectsAsync() => ListObjectsAsync(_db);
    internal static async Task<List<string>> ListObjectsAsync(PublishingDb db) =>
        [.. (await db.StringsAsync(ObjectsSql)).Select(item => System.Text.RegularExpressions.Regex.Replace(item, "__[0-9A-F]{8}$", string.Empty))];
    private async Task<int> TotalNewRowsAsync()
    {
        int total = 0;
        foreach (string table in PublishingSchemaTests.NewTables)
        {
            total += await _db.ScalarAsync<int>($"SELECT COUNT(*) FROM [dbo].[{table}]");
        }
        return total;
    }
    private static Dictionary<string, object?> RowFor(string table) => table switch
    {
        "PreparedImages" => PublishingDb.ImageRow(),
        "MetaConnections" => PublishingDb.MetaConnectionRow(),
        "PublishApprovals" => PublishingDb.ApprovalRow(Guid.NewGuid(), Guid.NewGuid()),
        "PublishJobs" => PublishingDb.JobRow(Guid.NewGuid()),
        "PublishAttempts" => PublishingDb.AttemptRow(Guid.NewGuid()),
        "PublishEvidence" => PublishingDb.EvidenceRow(Guid.NewGuid()),
        "DeliveryLinks" => PublishingDb.DeliveryLinkRow(Guid.NewGuid(), Guid.NewGuid()),
        "PublishAuditEntries" => PublishingDb.AuditRow(Guid.NewGuid(), Guid.NewGuid()),
        _ => throw new ArgumentOutOfRangeException(nameof(table), table, "Unknown table."),
    };
    private static Exception? FindSqlException(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException)
            {
                return current;
            }
        }
        return null;
    }
}
