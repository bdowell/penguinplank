using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Runs SQL scripts batch by batch the way <c>sqlcmd</c> would (the <c>GO</c> separator, <c>QUOTED_IDENTIFIER ON</c> which
/// SqlClient sets by default) so a test applies exactly the text a deployment would apply.
/// </summary>
internal static partial class SqlScriptRunner
{
    private const int ScriptCommandTimeoutSeconds = 300;
    public static IReadOnlyList<string> SplitBatches(string script) =>
        [.. GoSeparator().Split(script).Where(batch => !string.IsNullOrWhiteSpace(batch))];
    public static async Task ExecuteAsync(SqlConnection connection, IEnumerable<string> batches)
    {
        foreach (string batch in batches)
        {
            await using SqlCommand command = new(batch, connection) { CommandTimeout = ScriptCommandTimeoutSeconds };
            await command.ExecuteNonQueryAsync();
        }
    }
    public static Task ExecuteScriptAsync(SqlConnection connection, string script) => ExecuteAsync(connection, SplitBatches(script));
    /// <summary>
    /// Runs one of the shipped <c>deploy/sql</c> scripts: the sqlcmd-only directive lines are dropped and the scripting
    /// variables are substituted, so the statements that run are the shipped ones.
    /// </summary>
    public static async Task RunDeployScriptAsync(SqlConnection admin, string fileName, string databaseName, string loginName, string password)
    {
        string script = await File.ReadAllTextAsync(Path.Combine(FindRepositoryRoot(), "deploy", "sql", fileName));
        string[] lines = [.. script.Split('\n').Where(line => !line.TrimStart().StartsWith(':'))];
        string substituted = string.Join('\n', lines)
            .Replace("$(DbName)", databaseName, StringComparison.Ordinal)
            .Replace("$(LoginName)", loginName, StringComparison.Ordinal)
            .Replace("$(LoginPassword)", password, StringComparison.Ordinal);
        await PublishingDb.ExecuteAsync(admin, null, "USE [master];");
        await ExecuteScriptAsync(admin, substituted);
    }
    public static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PenguinPlank.sln")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GoSeparator();
}
