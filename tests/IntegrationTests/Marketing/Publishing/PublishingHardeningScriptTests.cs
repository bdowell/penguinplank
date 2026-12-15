using System.Text.RegularExpressions;
using IntegrationTests.Persistence;
using IntegrationTests.Support;
using Microsoft.Data.SqlClient;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Runs the real <c>deploy/sql/02-create-runtime-principal.sql</c> and then the optional
/// <c>deploy/sql/04-harden-social-publishing.sql</c> against the isolated, migrated test database (never any other
/// database) and checks the runtime principal's effective permissions on the publishing tables. The script is run twice to
/// prove it is idempotent. The temporary login is dropped afterwards.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class PublishingHardeningScriptTests
{
    private const int PermissionDenied = 229;
    private static readonly Regex s_batchSeparator = new(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static string ServerConnectionString { get; } =
        new SqlConnectionStringBuilder(SqlServerTestEnvironment.ServerConnectionString) { Pooling = false }.ConnectionString;
    private readonly SqlServerDatabaseFixture _fixture;
    private readonly PublishingDb _db;
    public PublishingHardeningScriptTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
        _db = new PublishingDb(fixture.ConnectionString);
    }
    [Fact]
    public async Task HardeningScript_RunTwice_RuntimeKeepsInsertSelectAndUpdateButCannotDeleteOrRewriteAuditAsync()
    {
        string loginName = TestLogins.NewName();
        string password = TestLogins.NewPassword();
        string databaseName = new SqlConnectionStringBuilder(_fixture.ConnectionString).InitialCatalog;
        ApprovedGraph graph = await _db.InsertApprovedGraphAsync();
        Dictionary<string, object?> audit = PublishingDb.AuditRow(graph.ApprovalId, graph.JobId);
        await _db.InsertAsync("PublishAuditEntries", audit);
        Dictionary<string, object?> link = PublishingDb.DeliveryLinkRow(graph.ImageId, graph.ApprovalId);
        await _db.InsertAsync("DeliveryLinks", link);
        Dictionary<string, object?> connection = PublishingDb.MetaConnectionRow();
        await _db.InsertAsync("MetaConnections", connection);
        await using SqlConnection admin = new(ServerConnectionString);
        await admin.OpenAsync();
        try
        {
            await RunScriptAsync(admin, "02-create-runtime-principal.sql", databaseName, loginName, password);
            await RunScriptAsync(admin, "04-harden-social-publishing.sql", databaseName, loginName, password);
            await RunScriptAsync(admin, "04-harden-social-publishing.sql", databaseName, loginName, password);
            await using SqlConnection runtime = new(ServerConnectionString);
            await runtime.OpenAsync();
            await PublishingDb.ExecuteAsync(runtime, null, $"USE [{databaseName}]; EXECUTE AS USER = N'{loginName}';");
            Assert.True(await PublishingDb.ExecuteScalarAsync<int>(runtime, "SELECT COUNT(*) FROM dbo.PublishAuditEntries") >= 1);
            await PublishingDb.ExecuteAsync(runtime, null, "INSERT INTO dbo.PublishAuditEntries (Id, OccurredAtUtc, ActorType, EventType, DetailRedacted, CreatedAtUtc, UpdatedAtUtc) VALUES (NEWID(), SYSDATETIMEOFFSET(), 'System', N'Probe', N'detail', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())");
            await AssertDeniedAsync(runtime, $"UPDATE dbo.PublishAuditEntries SET DetailRedacted = N'x' WHERE Id = '{audit["Id"]}'");
            foreach (string table in new[] { "PublishAuditEntries", "PublishApprovals", "PublishJobs", "PublishAttempts", "PublishEvidence", "PreparedImages", "DeliveryLinks", "MetaConnections" })
            {
                await AssertDeniedAsync(runtime, $"DELETE FROM dbo.{table} WHERE 1 = 0");
            }
            // The restriction is narrow: ordinary updates stay allowed (the triggers still guard what may change).
            await PublishingDb.ExecuteAsync(runtime, null, $"UPDATE dbo.PublishApprovals SET StateChangedAtUtc = SYSDATETIMEOFFSET() WHERE Id = '{graph.ApprovalId}'");
            await PublishingDb.ExecuteAsync(runtime, null, $"UPDATE dbo.PublishJobs SET UpdatedAtUtc = SYSDATETIMEOFFSET() WHERE Id = '{graph.JobId}'");
            await PublishingDb.ExecuteAsync(runtime, null, $"UPDATE dbo.DeliveryLinks SET ServeCount = ServeCount + 1 WHERE Id = '{link["Id"]}'");
            await PublishingDb.ExecuteAsync(runtime, null, $"UPDATE dbo.MetaConnections SET UpdatedAtUtc = SYSDATETIMEOFFSET() WHERE Id = '{connection["Id"]}'");
        }
        finally
        {
            try
            {
                await TestLogins.DropAsync(loginName);
            }
            finally
            {
                await _db.ExecuteAsync("DELETE FROM MetaConnections WHERE Id = @id", new SqlParameter("@id", (Guid)connection["Id"]!));
            }
        }
    }
    [Fact]
    public async Task HardeningScript_RuntimeUserMissing_FailsWithAClearErrorAsync()
    {
        string databaseName = new SqlConnectionStringBuilder(_fixture.ConnectionString).InitialCatalog;
        await using SqlConnection admin = new(ServerConnectionString);
        await admin.OpenAsync();
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => RunScriptAsync(admin, "04-harden-social-publishing.sql", databaseName, $"pp_missing_{Guid.NewGuid():N}"[..28], "unused"));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == 50030);
    }
    [Fact]
    public async Task HardeningScript_Header_StatesItIsNeverAppliedAutomaticallyAsync()
    {
        string script = await File.ReadAllTextAsync(Path.Combine(FindRepositoryRoot(), "deploy", "sql", "04-harden-social-publishing.sql"));
        Assert.Contains("NEVER APPLIED AUTOMATICALLY", script, StringComparison.Ordinal);
        Assert.Contains("must NOT be run against an existing installation", script, StringComparison.Ordinal);
        string apply = await File.ReadAllTextAsync(Path.Combine(FindRepositoryRoot(), "deploy", "Apply-Migrations.ps1"));
        Assert.DoesNotContain("04-harden", apply, StringComparison.Ordinal);
        string runtime = await File.ReadAllTextAsync(Path.Combine(FindRepositoryRoot(), "deploy", "sql", "02-create-runtime-principal.sql"));
        Assert.DoesNotContain("04-harden", runtime, StringComparison.Ordinal);
    }
    private static async Task AssertDeniedAsync(SqlConnection connection, string sql)
    {
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => PublishingDb.ExecuteAsync(connection, null, sql));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == PermissionDenied);
    }
    private static async Task RunScriptAsync(SqlConnection admin, string fileName, string databaseName, string loginName, string password)
    {
        string script = await File.ReadAllTextAsync(Path.Combine(FindRepositoryRoot(), "deploy", "sql", fileName));
        string[] lines = [.. script.Split('\n').Where(line => !line.TrimStart().StartsWith(':'))];
        string substituted = string.Join('\n', lines)
            .Replace("$(DbName)", databaseName, StringComparison.Ordinal)
            .Replace("$(LoginName)", loginName, StringComparison.Ordinal)
            .Replace("$(LoginPassword)", password, StringComparison.Ordinal);
        await PublishingDb.ExecuteAsync(admin, null, "USE [master];");
        foreach (string batch in s_batchSeparator.Split(substituted))
        {
            if (!string.IsNullOrWhiteSpace(batch))
            {
                await using SqlCommand command = new(batch, admin);
                await command.ExecuteNonQueryAsync();
            }
        }
    }
    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PenguinPlank.sln")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
