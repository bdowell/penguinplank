using PenguinPlank.Domain.Common;
namespace PenguinPlank.Domain.Wholesale;

/// <summary>A remembered match from an Etsy listing and its variations to a catalog variant.</summary>
public sealed class EtsyListingMatch : Entity
{
    /// <summary>Gets or sets the normalized listing description; see <see cref="EtsyListingKey"/>.</summary>
    public string ListingKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the catalog variant the listing was matched to.</summary>
    public Guid VariantId { get; set; }
}

/// <summary>Builds the key under which an Etsy listing's match is remembered.</summary>
public static class EtsyListingKey
{
    /// <summary>The longest key stored, matching the order line description column.</summary>
    public const int MaximumLength = 500;

    /// <summary>Normalizes a line description: whitespace collapsed to single spaces, trimmed and lower-cased.</summary>
    /// <param name="description">The line description, for example "Phone Stand (Wood Type: Walnut)".</param>
    /// <returns>The key, or <see langword="null"/> when the description is blank or too long.</returns>
    public static string? From(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        string key = string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        return key.Length > MaximumLength ? null : key;
    }
}
