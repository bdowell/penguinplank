namespace PenguinPlank.Contracts.Wholesale;

/// <summary>Request to confirm and import a review queue item with resolved SKU mappings.</summary>
/// <param name="ReviewItemId">The ID of the review item to confirm.</param>
/// <param name="LineVariantMappings">Map of line position to selected ProductVariant.Id.</param>
public sealed record WillaphantConfirmReviewRequest(
    Guid ReviewItemId,
    IReadOnlyDictionary<int, Guid> LineVariantMappings);
