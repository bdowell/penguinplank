namespace PenguinPlank.Contracts.CatalogImport;

/// <summary>
/// The apply request: the counts the Owner reviewed, which must equal the stored selection
/// (requirements 8.1, 8.2).
/// </summary>
public sealed record ApplyImportContract
{
    /// <summary>The number of selected Create rows the Owner expects.</summary>
    public required int ExpectedCreateRows { get; init; }

    /// <summary>The number of selected Update rows the Owner expects.</summary>
    public required int ExpectedUpdateRows { get; init; }
}
