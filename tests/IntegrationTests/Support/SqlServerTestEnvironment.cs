using Microsoft.Data.SqlClient;

namespace IntegrationTests.Support;

/// <summary>
/// Resolves which SQL Server the integration tests use. By default that is the local
/// <c>localhost\SQLEXPRESS</c> instance with Windows authentication; when the
/// <c>ConnectionStrings__SqlServer</c> environment variable is set (as the CI workflow does for its
/// SQL Server 2025 container) that server and credentials are used instead.
/// </summary>
/// <remarks>
/// Only the server and credentials of the configured connection string are used. Each test creates
/// its own uniquely named database, so any <c>Database</c>/<c>Initial Catalog</c> value in the
/// variable is dropped from the server-level connection.
/// </remarks>
internal static class SqlServerTestEnvironment
{
    /// <summary>The environment variable that overrides the SQL Server connection (used by CI).</summary>
    public const string ConnectionVariable = "ConnectionStrings__SqlServer";

    /// <summary>The server connection used when the variable is not set: local SQL Server Express.</summary>
    public const string DefaultServerConnectionString =
        "Server=localhost\\SQLEXPRESS;Integrated Security=True;TrustServerCertificate=True";

    /// <summary>The server-level connection string (no initial catalog) for this test run.</summary>
    public static string ServerConnectionString { get; } =
        ResolveServerConnectionString(Environment.GetEnvironmentVariable(ConnectionVariable));

    /// <summary>
    /// Returns the server-level connection string for a configured value, or the local default when
    /// the value is absent or blank. The initial catalog is removed so a server-level command such
    /// as <c>CREATE DATABASE</c> never targets a database that does not exist yet.
    /// </summary>
    /// <param name="configured">The value of the override variable, or <see langword="null"/>.</param>
    public static string ResolveServerConnectionString(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return DefaultServerConnectionString;
        }

        SqlConnectionStringBuilder builder = new(configured);
        builder.Remove("Initial Catalog");
        return builder.ConnectionString;
    }

    /// <summary>Returns <paramref name="serverConnectionString"/> targeting one named database.</summary>
    public static string ForDatabase(string serverConnectionString, string database) =>
        new SqlConnectionStringBuilder(serverConnectionString) { InitialCatalog = database }.ConnectionString;
}
