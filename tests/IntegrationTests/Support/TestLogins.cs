using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.SqlClient;
namespace IntegrationTests.Support;
/// <summary>
/// Creates names for, and reliably removes, the temporary server logins that the principal tests use. Only logins whose name
/// starts with <see cref="Prefix"/> are ever touched. A login cannot be dropped while a session still runs as it, and the
/// server closes the session of a disposed connection asynchronously, so the drop first ends the sessions of that login.
/// </summary>
internal static class TestLogins
{
    public const string Prefix = "pp_test_";
    private const int LoginStillInUse = 15434;
    private const int MaximumDropAttempts = 5;
    private static readonly DateTime s_processStartUtc = Process.GetCurrentProcess().StartTime.ToUniversalTime();
    private static string AdminConnectionString { get; } =
        new SqlConnectionStringBuilder(SqlServerTestEnvironment.ServerConnectionString) { Pooling = false, InitialCatalog = "master" }.ConnectionString;
    public static string NewName() => $"{Prefix}{Guid.NewGuid():N}"[..28];
    public static string NewPassword() => $"Pp!{Guid.NewGuid():N}aA1";
    /// <summary>Ends every session of the login, clears the connection pools and drops the login, retrying while it is still in use.</summary>
    public static async Task DropAsync(string loginName)
    {
        RequireTestLogin(loginName);
        SqlConnection.ClearAllPools();
        await using SqlConnection admin = new(AdminConnectionString);
        await admin.OpenAsync();
        for (int attempt = 1; ; attempt++)
        {
            await KillSessionsAsync(admin, loginName);
            try
            {
                await ExecuteAsync(admin, $"IF SUSER_ID(N'{loginName}') IS NOT NULL DROP LOGIN [{loginName}];");
                return;
            }
            catch (SqlException exception) when (exception.Number == LoginStillInUse && attempt < MaximumDropAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt));
            }
        }
    }
    /// <summary>
    /// Drops test logins left behind by earlier runs: only names with the exact test prefix that were created before this test
    /// process started. A login that cannot be dropped (for example one in use by a concurrent run) is skipped.
    /// </summary>
    public static async Task RemoveStaleAsync()
    {
        double ageSeconds = Math.Max(0, (DateTime.UtcNow - s_processStartUtc).TotalSeconds);
        List<string> stale = [];
        await using (SqlConnection admin = new(AdminConnectionString))
        {
            await admin.OpenAsync();
            await using SqlCommand command = new(
                "SELECT name FROM sys.server_principals WHERE type = 'S' AND LEFT(name, @length) = @prefix COLLATE Latin1_General_100_BIN2 AND DATEDIFF(SECOND, create_date, SYSDATETIME()) > @age",
                admin);
            command.Parameters.AddWithValue("@length", Prefix.Length);
            command.Parameters.AddWithValue("@prefix", Prefix);
            command.Parameters.AddWithValue("@age", (int)ageSeconds);
            await using SqlDataReader reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                stale.Add(reader.GetString(0));
            }
        }
        foreach (string loginName in stale)
        {
            try
            {
                await DropAsync(loginName);
            }
            catch (SqlException)
            {
                // Best effort: the next run tries again.
            }
        }
    }
    private static async Task KillSessionsAsync(SqlConnection admin, string loginName)
    {
        List<int> sessions = [];
        await using (SqlCommand command = new("SELECT session_id FROM sys.dm_exec_sessions WHERE (login_name = @login OR original_login_name = @login) AND session_id <> @@SPID", admin))
        {
            command.Parameters.AddWithValue("@login", loginName);
            await using SqlDataReader reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                sessions.Add(reader.GetInt16(0));
            }
        }
        foreach (int session in sessions)
        {
            try
            {
                await ExecuteAsync(admin, $"KILL {session.ToString(CultureInfo.InvariantCulture)};");
            }
            catch (SqlException)
            {
                // The session ended by itself between the query and the KILL.
            }
        }
    }
    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using SqlCommand command = new(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
    private static void RequireTestLogin(string loginName)
    {
        if (!loginName.StartsWith(Prefix, StringComparison.Ordinal) || loginName.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            throw new ArgumentException("Only plain pp_test_ logins may be dropped by the tests.", nameof(loginName));
        }
    }
}
