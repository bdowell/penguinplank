namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Groups Shopify product types and suggests a <see cref="TrackingMode"/> for each
/// (catalog-csv-import requirements 7.3, 7.4).
/// </summary>
public static class TypeTrackingSuggestion
{
    /// <summary>The label that stands for a blank Shopify type.</summary>
    public const string NoTypeLabel = "(no type)";

    private const string BoardSuffix = "board";
    private const string CharcuterieType = "charcuterie";

    /// <summary>Normalizes a Shopify type to the key used by the type tracking table.</summary>
    /// <param name="shopifyType">The Shopify type; may be null or blank.</param>
    /// <returns>The trimmed, lowercased type, or <see cref="NoTypeLabel"/> when blank.</returns>
    public static string TypeKey(string? shopifyType)
    {
        if (string.IsNullOrWhiteSpace(shopifyType))
        {
            return NoTypeLabel;
        }

        return shopifyType.Trim().ToLowerInvariant();
    }

    /// <summary>Suggests a tracking mode for a Shopify type.</summary>
    /// <param name="shopifyType">The Shopify type; may be null or blank.</param>
    /// <returns>
    /// <see cref="TrackingMode.Serialized"/> when the type key ends with <c>board</c> or equals
    /// <c>charcuterie</c>; otherwise <see cref="TrackingMode.Quantity"/>.
    /// </returns>
    public static TrackingMode Suggest(string? shopifyType)
    {
        string key = TypeKey(shopifyType);

        bool serialized = key.EndsWith(BoardSuffix, StringComparison.Ordinal)
            || string.Equals(key, CharcuterieType, StringComparison.Ordinal);

        return serialized ? TrackingMode.Serialized : TrackingMode.Quantity;
    }
}
