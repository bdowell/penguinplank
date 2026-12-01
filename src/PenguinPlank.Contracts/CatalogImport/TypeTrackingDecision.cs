namespace PenguinPlank.Contracts.CatalogImport;

/// <summary>
/// The Owner's confirmed tracking mode for one Shopify type (requirement 7.5).
/// </summary>
public sealed record TypeTrackingDecision
{
    /// <summary>The normalized type key from <see cref="TypeTrackingRowResponse.TypeKey"/>.</summary>
    public required string TypeKey { get; init; }

    /// <summary>The confirmed tracking mode as a stable string ("Serialized" or "Quantity").</summary>
    public required string TrackingMode { get; init; }
}
