using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Wholesale;

/// <summary>Validates the Shopify order a marketplace order is linked to.</summary>
public static class ShopifyOrderReferencePolicy
{
    /// <summary>The longest reference accepted, enough for an order name or a Shopify order global id.</summary>
    public const int MaximumLength = 64;

    /// <summary>Trims the reference; a blank reference removes the link.</summary>
    /// <param name="reference">The order name (for example "#1042") or id as entered.</param>
    /// <returns>The trimmed reference, <see langword="null"/> to unlink, or a validation failure.</returns>
    public static Result<string?> Normalize(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return Result.Success<string?>(null);
        }

        string trimmed = reference.Trim();
        if (trimmed.Length > MaximumLength)
        {
            return Result.Failure<string?>(ErrorCode.Validation, $"The Shopify order reference must be {MaximumLength} characters or fewer.");
        }

        if (trimmed.Any(char.IsControl))
        {
            return Result.Failure<string?>(ErrorCode.Validation, "The Shopify order reference cannot contain control characters.");
        }

        return Result.Success<string?>(trimmed);
    }
}
