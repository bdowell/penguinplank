using System.Globalization;

namespace PenguinPlank.Domain.Marketing;

/// <summary>The availability of a variant and a one-sentence reason for the warning.</summary>
/// <param name="State">The availability state.</param>
/// <param name="Reason">A caller-safe sentence naming the state and why it applies.</param>
public sealed record SocialAvailabilityResult(AvailabilityState State, string Reason);

/// <summary>
/// Decides whether a variant can honestly be announced as in stock. The sellable quantity is the
/// lower of the Shopify available quantity and the workshop quantity not held by allocations.
/// </summary>
public static class SocialAvailabilityPolicy
{
    private const string DefaultShopifyUnknownReason = "Shopify stock for this variant is not known.";
    private const string LocalUnknownReason = "The workshop quantity for this variant is not known.";
    private const string NeverSyncedReason = "Shopify stock has not been synced.";
    private const string OutOfStockReason = "No sellable stock is left after workshop allocations and Shopify availability.";
    private const string AvailableReason = "Sellable stock is above zero and the Shopify sync is recent.";

    /// <summary>Evaluates availability. The checks run in this order: Unknown, Stale, OutOfStock, Available.</summary>
    /// <param name="shopifyAvailable">The Shopify available quantity at the workshop, or <see langword="null"/> when unknown.</param>
    /// <param name="shopifyUnknownReason">
    /// The reason Shopify's quantity is unknown (not linked, not synced, no record), or <see langword="null"/>
    /// when it is known. A non-blank value makes the result Unknown even when a quantity is passed, and is used
    /// as the reason sentence.
    /// </param>
    /// <param name="syncedAtUtc">When Shopify stock was last synced, or <see langword="null"/> when never.</param>
    /// <param name="localUnallocated">The workshop quantity not held by allocations, or <see langword="null"/> when unknown.</param>
    /// <param name="now">The current instant.</param>
    /// <param name="freshnessLimit">The longest age of a sync that still counts as fresh. A sync exactly this old is fresh.</param>
    /// <returns>The state and its reason.</returns>
    public static SocialAvailabilityResult Evaluate(
        int? shopifyAvailable,
        string? shopifyUnknownReason,
        DateTimeOffset? syncedAtUtc,
        int? localUnallocated,
        DateTimeOffset now,
        TimeSpan freshnessLimit)
    {
        if (!string.IsNullOrWhiteSpace(shopifyUnknownReason))
        {
            return new SocialAvailabilityResult(AvailabilityState.Unknown, shopifyUnknownReason.Trim());
        }

        if (shopifyAvailable is not int shopify)
        {
            return new SocialAvailabilityResult(AvailabilityState.Unknown, DefaultShopifyUnknownReason);
        }

        if (localUnallocated is not int local)
        {
            return new SocialAvailabilityResult(AvailabilityState.Unknown, LocalUnknownReason);
        }

        if (syncedAtUtc is not DateTimeOffset syncedAt)
        {
            return new SocialAvailabilityResult(AvailabilityState.Stale, NeverSyncedReason);
        }

        if (now - syncedAt > freshnessLimit)
        {
            string hours = freshnessLimit.TotalHours.ToString("0.##", CultureInfo.InvariantCulture);
            return new SocialAvailabilityResult(
                AvailabilityState.Stale,
                string.Create(CultureInfo.InvariantCulture, $"Shopify stock was last synced more than {hours} hours ago."));
        }

        if (Math.Min(shopify, local) <= 0)
        {
            return new SocialAvailabilityResult(AvailabilityState.OutOfStock, OutOfStockReason);
        }

        return new SocialAvailabilityResult(AvailabilityState.Available, AvailableReason);
    }
}
