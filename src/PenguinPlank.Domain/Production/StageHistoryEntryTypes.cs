namespace PenguinPlank.Domain.Production;

/// <summary>The values of <see cref="StageHistory.EntryType"/>.</summary>
public static class StageHistoryEntryTypes
{
    /// <summary>The longest entry type, matching the column length.</summary>
    public const int MaximumLength = 32;

    /// <summary>A line moved to another stage.</summary>
    public const string Transition = "Transition";

    /// <summary>An Owner corrected the stage of a line (requirement 4.10).</summary>
    public const string Correction = "Correction";
}
