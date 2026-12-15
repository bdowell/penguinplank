using System.Text.RegularExpressions;
using IntegrationTests.Support;
using Microsoft.Data.SqlClient;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// One uniquely named database created on the test server and dropped on disposal. It never targets an existing database:
/// the name is generated here, and the optional default collation lets a test prove that a column does not depend on it.
/// </summary>
internal sealed partial class IsolatedDatabase : IAsyncDisposable
{
    private IsolatedDatabase(string name, PublishingDb db)
    {
        Name = name;
        Db = db;
    }
    public string Name { get; }
    public PublishingDb Db { get; }
    public static async Task<IsolatedDatabase> CreateAsync(string? defaultCollation = null)
    {
        if (defaultCollation is not null && !CollationPattern().IsMatch(defaultCollation))
        {
            throw new ArgumentException("The collation name is not a plain identifier.", nameof(defaultCollation));
        }
        string name = $"PenguinPlank_PublishingIso_{Guid.NewGuid():N}";
        await using SqlConnection connection = new(SqlServerTestEnvironment.ServerConnectionString);
        await connection.OpenAsync();
        string collation = defaultCollation is null ? string.Empty : $" COLLATE {defaultCollation}";
        await PublishingDb.ExecuteAsync(connection, null, $"CREATE DATABASE [{name}]{collation}");
        return new IsolatedDatabase(name, new PublishingDb(SqlServerTestEnvironment.ForDatabase(SqlServerTestEnvironment.ServerConnectionString, name)));
    }
    public async ValueTask DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        await using SqlConnection connection = new(SqlServerTestEnvironment.ServerConnectionString);
        await connection.OpenAsync();
        await PublishingDb.ExecuteAsync(
            connection,
            null,
            $"IF DB_ID(N'{Name}') IS NOT NULL BEGIN ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]; END");
    }
    [GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial Regex CollationPattern();
}
