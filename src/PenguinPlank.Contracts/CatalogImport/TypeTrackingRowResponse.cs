namespace PenguinPlank.Contracts.CatalogImport;

/// <summary>
/// One row of the per-Shopify-type tracking table (requirement 7.3).
/// </summary>
public sealed record TypeTrackingRowResponse
{
    /// <summary>The normalized (trimmed, lowercased) type key used in decisions; "(no type)" when blank.</summary>
    public required string TypeKey { get; init; }

    /// <summary>The type as it should be displayed.</summary>
    public required string DisplayType { get; init; }

    /// <summary>The number of Create variants under this type.</summary>
    public required int VariantCount { get; init; }

    /// <summary>The suggested tracking mode as a stable string ("Serialized" or "Quantity").</summary>
    public required string SuggestedTrackingMode { get; init; }

    /// <summary>The Owner-confirmed tracking mode, or <see langword="null"/> until confirmed.</summary>
    public string? ConfirmedTrackingMode { get; init; }
}
