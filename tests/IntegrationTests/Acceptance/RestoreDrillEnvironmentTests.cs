using IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace IntegrationTests.Acceptance;

/// <summary>
/// The decisions that keep the restore drill running in CI: when it may be skipped, and which SQL
/// Server the integration tests target. Both are pure functions of explicit inputs.
/// </summary>
public sealed class RestoreDrillEnvironmentTests
{
    [Fact]
    public void FindMissingPrerequisite_LinuxWithSharedRootAndTools_ReturnsNull()
    {
        string? missing = RestoreDrillEnvironment.FindMissingPrerequisite(
            isWindows: false,
            usesLocalWindowsInstance: false,
            sharedWorkRoot: "/tmp/pp-restore-drill",
            isOnPath: _ => true);

        Assert.Null(missing);
    }

    [Fact]
    public void FindMissingPrerequisite_RemoteServerWithoutSharedRoot_ExplainsTheSharedFolderNeed()
    {
        string? missing = RestoreDrillEnvironment.FindMissingPrerequisite(
            isWindows: false,
            usesLocalWindowsInstance: false,
            sharedWorkRoot: null,
            isOnPath: _ => true);

        Assert.Contains(RestoreDrillEnvironment.WorkRootVariable, missing, StringComparison.Ordinal);
    }

    [Fact]
    public void FindMissingPrerequisite_LocalWindowsInstanceWithoutSharedRoot_ReturnsNull()
    {
        string? missing = RestoreDrillEnvironment.FindMissingPrerequisite(
            isWindows: true,
            usesLocalWindowsInstance: true,
            sharedWorkRoot: null,
            isOnPath: _ => true);

        Assert.Null(missing);
    }

    [Theory]
    [InlineData(false, "sqlcmd")]
    [InlineData(false, "pwsh")]
    [InlineData(true, "sqlcmd.exe")]
    [InlineData(true, "powershell.exe")]
    public void FindMissingPrerequisite_MissingTool_NamesTheTool(bool isWindows, string absentTool)
    {
        string? missing = RestoreDrillEnvironment.FindMissingPrerequisite(
            isWindows,
            usesLocalWindowsInstance: isWindows,
            sharedWorkRoot: "shared",
            isOnPath: tool => !string.Equals(tool, absentTool, StringComparison.Ordinal));

        Assert.Contains(absentTool, missing, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveServerConnectionString_Blank_UsesTheLocalDefault()
    {
        Assert.Equal(
            SqlServerTestEnvironment.DefaultServerConnectionString,
            SqlServerTestEnvironment.ResolveServerConnectionString("  "));
    }

    [Fact]
    public void ResolveServerConnectionString_Configured_KeepsServerAndCredentialsButDropsTheCatalog()
    {
        string resolved = SqlServerTestEnvironment.ResolveServerConnectionString(
            "Server=localhost,1433;Database=PenguinPlank_CI;User Id=sa;Password=p@ss;TrustServerCertificate=True");

        SqlConnectionStringBuilder builder = new(resolved);
        Assert.Equal("localhost,1433", builder.DataSource);
        Assert.Equal("sa", builder.UserID);
        Assert.Equal("p@ss", builder.Password);
        Assert.Equal(string.Empty, builder.InitialCatalog);
    }
}
