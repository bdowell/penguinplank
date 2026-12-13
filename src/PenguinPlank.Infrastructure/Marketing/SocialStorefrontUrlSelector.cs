namespace PenguinPlank.Infrastructure.Marketing;

/// <summary>A channel listing row read for storefront URL selection. Only these four values are ever loaded.</summary>
/// <param name="VariantId">The listed variant.</param>
/// <param name="Sku">The variant SKU, used only to order the fallback and never returned to a caller.</param>
/// <param name="Channel">The channel name stored on the listing.</param>
/// <param name="Url">The listing URL.</param>
internal sealed record StorefrontListing(Guid VariantId, string Sku, string Channel, string? Url);

/// <summary>
/// Picks the public storefront URL for a product from its variants' channel listings. Pure: it takes the
/// listings as plain values so the rule can be exercised without a database.
/// </summary>
internal static class SocialStorefrontUrlSelector
{
    /// <summary>The channel name of Shopify listings, matched without regard to case.</summary>
    public const string ShopifyChannel = "Shopify";

    /// <summary>
    /// Chooses the URL: the preferred variant's Shopify listing when it has a usable one, otherwise the first usable
    /// Shopify listing among the product's variants ordered by SKU, otherwise <see langword="null"/>.
    /// </summary>
    /// <param name="listings">The listings of every variant of the product.</param>
    /// <param name="preferredVariantId">The chosen or batch variant, if any.</param>
    /// <returns>The URL, or <see langword="null"/> when none qualifies.</returns>
    public static string? Select(IReadOnlyList<StorefrontListing> listings, Guid? preferredVariantId)
    {
        ArgumentNullException.ThrowIfNull(listings);

        List<(StorefrontListing Listing, string Url)> usable = [];
        foreach (StorefrontListing listing in listings)
        {
            if (IsShopify(listing.Channel) && TryNormalizeHttpsUrl(listing.Url, out string url))
            {
                usable.Add((listing, url));
            }
        }

        if (usable.Count == 0)
        {
            return null;
        }

        if (preferredVariantId is { } preferred)
        {
            string? own = usable
                .Where(entry => entry.Listing.VariantId == preferred)
                .Select(entry => entry.Url)
                .Order(StringComparer.Ordinal)
                .FirstOrDefault();
            if (own is not null)
            {
                return own;
            }
        }

        return usable
            .OrderBy(entry => entry.Listing.Sku, StringComparer.Ordinal)
            .ThenBy(entry => entry.Url, StringComparer.Ordinal)
            .Select(entry => entry.Url)
            .First();
    }

    private static bool IsShopify(string? channel) =>
        string.Equals(channel?.Trim(), ShopifyChannel, StringComparison.OrdinalIgnoreCase);

    private static bool TryNormalizeHttpsUrl(string? text, out string url)
    {
        url = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed) || parsed.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        url = trimmed;
        return true;
    }
}
