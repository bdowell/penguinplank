namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The Owner's decisions that shape a plan. A changed decision produces a different plan.</summary>
/// <param name="IncludeArchived">Whether archived Shopify handles are imported.</param>
/// <param name="TypeTracking">The confirmed tracking mode per type key.</param>
/// <param name="AcceptedSuggestions">Record numbers whose SKU suggestion was accepted.</param>
/// <param name="DeclinedSuggestions">Record numbers whose SKU suggestion was declined.</param>
/// <param name="SelectionOverrides">Record number to selected flag; overrides the default selection.</param>
public sealed record ImportDecisions(
    bool IncludeArchived,
    IReadOnlyDictionary<string, TrackingMode> TypeTracking,
    IReadOnlySet<int> AcceptedSuggestions,
    IReadOnlySet<int> DeclinedSuggestions,
    IReadOnlyDictionary<int, bool> SelectionOverrides);
