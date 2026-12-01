namespace PenguinPlank.Contracts.CatalogImport;

/// <summary>
/// One Channel_Owned_Field difference between the current catalog value and the imported value
/// (requirement 7.7).
/// </summary>
public sealed record FieldDiffResponse
{
    /// <summary>The field name ("Name", "Category", "PublicDescription", "RetailPrice", or "Barcode").</summary>
    public required string Field { get; init; }

    /// <summary>The current catalog value as text, or <see langword="null"/> when unset.</summary>
    public string? Before { get; init; }

    /// <summary>The imported value as text, or <see langword="null"/> when the value would be cleared.</summary>
    public string? After { get; init; }
}
