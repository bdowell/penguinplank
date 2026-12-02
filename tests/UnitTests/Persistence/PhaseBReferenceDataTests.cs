using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace UnitTests.Persistence;

/// <summary>
/// Verifies the content and idempotency guards of the Phase B reference-data seed script
/// without a database (requirements 17.7, 17.8, 1.10, 3.1).
/// </summary>
public sealed class PhaseBReferenceDataTests
{
    [Fact]
    public void DefaultBoardStageNames_AreTheSpecifiedStagesInOrder()
    {
        string[] expected =
        [
            "Planned", "Glue-up", "Flatten/Dimension", "CNC/Detailing", "Sanding", "Grain raising",
            "Final sanding", "Oiling", "Conditioning", "Quality check", "Ready",
        ];

        Assert.Equal(expected, PhaseBReferenceData.DefaultBoardStageNames);
    }

    [Fact]
    public void BuildSeedSql_Always_SeedsEachRowBehindAnExistenceGuard()
    {
        string sql = PhaseBReferenceData.BuildSeedSql();

        Assert.Equal(3, CountOccurrences(sql, "IF NOT EXISTS"));
        Assert.Contains("INSERT INTO [Locations]", sql, StringComparison.Ordinal);
        Assert.Contains("INSERT INTO [ProductionWorkflows]", sql, StringComparison.Ordinal);
        Assert.Contains("INSERT INTO [WorkflowStages]", sql, StringComparison.Ordinal);
        Assert.Contains("N'WORKSHOP'", sql, StringComparison.Ordinal);
        Assert.Contains("N'QUARANTINE'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildSeedSql_Always_NeverUpdatesDeletesOrSeedsStockOrSales()
    {
        string sql = PhaseBReferenceData.BuildSeedSql();

        Assert.DoesNotContain("UPDATE ", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DELETE ", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("InventoryBalances", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("InventoryMovement", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("Sales", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("ProductPieces", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildSeedSql_CalledTwice_ReturnsEquivalentScriptExceptForGeneratedStageIds()
    {
        Assert.Equal(PhaseBReferenceData.BuildSeedSql(), PhaseBReferenceData.BuildSeedSql());
    }

    private static int CountOccurrences(string text, string value)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
