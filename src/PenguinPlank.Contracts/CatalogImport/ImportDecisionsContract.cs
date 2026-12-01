namespace PenguinPlank.Contracts.CatalogImport;

/// <summary>
/// The Owner's decisions for a preview. A <c>PUT</c> replaces all decisions and recomputes the plan
/// without a new upload (requirements 7.5, 7.9, 7.10).
/// </summary>
public sealed record ImportDecisionsContract
{
    /// <summary>Whether archived Shopify products are included.</summary>
    public bool IncludeArchived { get; init; }

    /// <summary>The confirmed tracking mode per Shopify type.</summary>
    public IReadOnlyList<TypeTrackingDecision> TypeTracking { get; init; } = [];

    /// <summary>Record numbers whose SKU suggestion the Owner accepted.</summary>
    public IReadOnlyList<int> AcceptedSuggestionRecordNumbers { get; init; } = [];

    /// <summary>Record numbers whose SKU suggestion the Owner declined.</summary>
    public IReadOnlyList<int> DeclinedSuggestionRecordNumbers { get; init; } = [];

    /// <summary>Per-record selection overrides keyed by record number; true selects, false deselects.</summary>
    public IReadOnlyDictionary<int, bool> SelectionOverrides { get; init; } = new Dictionary<int, bool>();
}
