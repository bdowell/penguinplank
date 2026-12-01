using System.Text.RegularExpressions;
using IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace IntegrationTests.Persistence;

/// <summary>
/// Runs the real <c>deploy/sql/02-create-runtime-principal.sql</c> against an isolated, migrated
/// SQL Server database and verifies the runtime principal's effective permissions (task 17.3,
/// requirements A6 8.1 and A4 6.7, 2.3, 2.5): the principal can INSERT and SELECT on the
/// append-only tables (<c>AuditEntries</c>, <c>CareProfileVersions</c>) but UPDATE and DELETE are
/// refused, while ordinary tables stay writable.
/// </summary>
/// <remarks>
/// The script is executed by this test rather than by <c>sqlcmd</c>: the sqlcmd-only lines
/// (<c>:setvar</c>, <c>:on error</c>) are dropped, the three variables are substituted, and the
/// script is split on its <c>GO</c> separators, so the statements that run are exactly the shipped
/// ones. The test connection acts as the principal with <c>EXECUTE AS USER</c> instead of a SQL
/// login, which needs no mixed-mode authentication on the instance. The login is dropped afterwards.
/// </remarks>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class RuntimePrincipalGrantsTests
{
    private static string ServerConnectionString { get; } =
        new SqlConnectionStringBuilder(SqlServerTestEnvironment.ServerConnectionString) { Pooling = false }.ConnectionString;

    private const int PermissionDeniedErrorNumber = 229;

    private static readonly Regex s_batchSeparator =
        new(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly SqlServerDatabaseFixture _fixture;

    public RuntimePrincipalGrantsTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task RuntimePrincipalScript_AppendOnlyTables_AllowsInsertAndSelectButRefusesUpdateAndDeleteAsync()
    {
        string loginName = $"pp_test_{Guid.NewGuid():N}"[..28];
        string password = $"Pp!{Guid.NewGuid():N}aA1";
        string databaseName = new SqlConnectionStringBuilder(_fixture.ConnectionString).InitialCatalog;
        Guid seededProfileId = Guid.NewGuid();
        Guid seededVersionId = Guid.NewGuid();
        Guid seededAuditId = Guid.NewGuid();

        await using SqlConnection admin = new(ServerConnectionString);
        await admin.OpenAsync();

        try
        {
            await SeedAppendOnlyRowsAsync(admin, databaseName, seededProfileId, seededVersionId, seededAuditId);

            // Run twice: the script must be idempotent and the DENYs must hold after a re-run.
            await RunRuntimePrincipalScriptAsync(admin, databaseName, loginName, password);
            await RunRuntimePrincipalScriptAsync(admin, databaseName, loginName, password);

            await using SqlConnection runtime = new(ServerConnectionString);
            await runtime.OpenAsync();
            await ExecuteAsync(runtime, $"USE [{databaseName}]; EXECUTE AS USER = N'{loginName}';");

            // SELECT and INSERT succeed on both append-only tables. The database is shared with other
            // tests, so compare counts before and after instead of asserting absolute values.
            int auditBefore = await ScalarAsync(runtime, "SELECT COUNT(*) FROM dbo.AuditEntries");
            int versionsBefore = await ScalarAsync(runtime, "SELECT COUNT(*) FROM dbo.CareProfileVersions");
            await ExecuteAsync(runtime, InsertAuditSql(Guid.NewGuid()));
            await ExecuteAsync(runtime, InsertCareVersionSql(Guid.NewGuid(), seededProfileId, versionNumber: 2));
            Assert.Equal(auditBefore + 1, await ScalarAsync(runtime, "SELECT COUNT(*) FROM dbo.AuditEntries"));
            Assert.Equal(versionsBefore + 1, await ScalarAsync(runtime, "SELECT COUNT(*) FROM dbo.CareProfileVersions"));

            // UPDATE and DELETE are refused with a permission-denied error.
            await AssertPermissionDeniedAsync(runtime, $"UPDATE dbo.AuditEntries SET Action = N'tampered' WHERE Id = '{seededAuditId}'");
            await AssertPermissionDeniedAsync(runtime, $"DELETE FROM dbo.AuditEntries WHERE Id = '{seededAuditId}'");
            await AssertPermissionDeniedAsync(runtime, $"UPDATE dbo.CareProfileVersions SET Guidance = N'tampered' WHERE Id = '{seededVersionId}'");
            await AssertPermissionDeniedAsync(runtime, $"DELETE FROM dbo.CareProfileVersions WHERE Id = '{seededVersionId}'");

            // The restriction is narrow: an ordinary table keeps its db_datawriter rights.
            await ExecuteAsync(runtime, $"UPDATE dbo.CareProfiles SET Name = N'renamed' WHERE Id = '{seededProfileId}'");
        }
        finally
        {
            await ExecuteAsync(admin, $"IF SUSER_ID(N'{loginName}') IS NOT NULL DROP LOGIN [{loginName}];");
        }
    }

    private static async Task SeedAppendOnlyRowsAsync(
        SqlConnection admin,
        string databaseName,
        Guid profileId,
        Guid versionId,
        Guid auditId)
    {
        await ExecuteAsync(admin, $"USE [{databaseName}];");
        await ExecuteAsync(
            admin,
            "INSERT INTO dbo.CareProfiles (Id, Name, ActiveFlag, CreatedAtUtc, UpdatedAtUtc) " +
            $"VALUES ('{profileId}', N'Seed profile', 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())");
        await ExecuteAsync(admin, InsertCareVersionSql(versionId, profileId, versionNumber: 1));
        await ExecuteAsync(admin, InsertAuditSql(auditId));
    }

    private static string InsertAuditSql(Guid id) =>
        "INSERT INTO dbo.AuditEntries (Id, ActorId, Action, EntityType, EntityId, Timestamp, PermittedChangeSummary, CreatedAtUtc, UpdatedAtUtc) " +
        $"VALUES ('{id}', '{Guid.NewGuid()}', N'Created', N'Seed', '{Guid.NewGuid()}', SYSDATETIMEOFFSET(), N'summary', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())";

    private static string InsertCareVersionSql(Guid id, Guid profileId, int versionNumber) =>
        "INSERT INTO dbo.CareProfileVersions (Id, CareProfileId, VersionNumber, Guidance, CreatedAtUtc, UpdatedAtUtc) " +
        $"VALUES ('{id}', '{profileId}', {versionNumber}, N'Wipe clean', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())";

    /// <summary>Executes the shipped script batch by batch, with its sqlcmd variables substituted.</summary>
    private static async Task RunRuntimePrincipalScriptAsync(
        SqlConnection admin,
        string databaseName,
        string loginName,
        string password)
    {
        string script = await File.ReadAllTextAsync(
            Path.Combine(FindRepositoryRoot(), "deploy", "sql", "02-create-runtime-principal.sql"));

        // Drop sqlcmd-only directives; the variables they define are substituted below.
        string[] lines = script
            .Split('\n')
            .Where(line => !line.TrimStart().StartsWith(':'))
            .ToArray();

        string substituted = string.Join('\n', lines)
            .Replace("$(DbName)", databaseName, StringComparison.Ordinal)
            .Replace("$(LoginName)", loginName, StringComparison.Ordinal)
            .Replace("$(LoginPassword)", password, StringComparison.Ordinal);

        await ExecuteAsync(admin, "USE [master];");

        foreach (string batch in s_batchSeparator.Split(substituted))
        {
            if (string.IsNullOrWhiteSpace(batch))
            {
                continue;
            }

            await ExecuteAsync(admin, batch);
        }
    }

    private static async Task AssertPermissionDeniedAsync(SqlConnection connection, string sql)
    {
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(connection, sql));

        Assert.Equal(PermissionDeniedErrorNumber, exception.Number);
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using SqlCommand command = new(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sql)
    {
        await using SqlCommand command = new(sql, connection);
        object? value = await command.ExecuteScalarAsync();

        return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(GetSourceFilePath())! })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "deploy", "sql", "02-create-runtime-principal.sql")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new InvalidOperationException("Could not locate the repository root containing deploy/sql.");
    }

    private static string GetSourceFilePath([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
