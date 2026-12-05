using System.Globalization;
using PenguinPlank.Contracts.Wholesale;
namespace PenguinPlank.Web.Fulfillment;

/// <summary>Wording for the plan header and the order selector. Pure so it can be tested without rendering.</summary>
public static class PlanText
{
    /// <summary>Describes the selected orders: the order number and ship date for one, the count and earliest ship date for a batch.</summary>
    /// <param name="selected">The selected orders.</param>
    /// <returns>The headline, or an empty string when nothing is selected.</returns>
    public static string Headline(IReadOnlyList<FaireOrderResponse> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        if (selected.Count == 0)
        {
            return string.Empty;
        }

        if (selected.Count == 1)
        {
            return string.Create(CultureInfo.CurrentCulture, $"Order {selected[0].OrderNumber}, ships {selected[0].ShipDate:d}");
        }

        DateOnly earliest = selected.Min(order => order.ShipDate);
        return string.Create(CultureInfo.CurrentCulture, $"{selected.Count} orders, earliest ship date {earliest:d}");
    }

    /// <summary>Counts the units on an order.</summary>
    /// <param name="order">The order.</param>
    /// <returns>The units across its lines.</returns>
    public static int Units(FaireOrderResponse order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order.Lines.Sum(line => line.Quantity);
    }

    /// <summary>Counts the lines that have no catalog match yet.</summary>
    /// <param name="order">The order.</param>
    /// <returns>The unmatched line count.</returns>
    public static int UnmatchedLines(FaireOrderResponse order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order.Lines.Count(line => line.VariantId is null);
    }

    /// <summary>Describes when inventory was last synced.</summary>
    /// <param name="lastSuccessfulSyncUtc">The last successful sync, or <see langword="null"/> when none has finished.</param>
    /// <returns>The time in the viewer's local zone, or "never".</returns>
    public static string SyncTime(DateTimeOffset? lastSuccessfulSyncUtc) =>
        lastSuccessfulSyncUtc is DateTimeOffset value
            ? value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : "never";

    /// <summary>Explains why a variant's Shopify quantity is unknown.</summary>
    /// <param name="reasonCode">The reason code the server returned, or <c>ReadFailed</c> when the quantities could not be read.</param>
    /// <returns>A sentence naming the specific reason.</returns>
    public static string UnknownReason(string? reasonCode) => reasonCode switch
    {
        "NoInventorySynced" => "No Shopify inventory has been synced for the selected locations yet.",
        "NoLocationsSelected" => "No location is selected for fulfillment in Settings.",
        "SelectedLocationsNotInShopify" => "The locations selected for fulfillment are not Shopify locations, so Shopify reports no stock for them.",
        "VariantNotLinked" => "This variant is not linked to a Shopify variant.",
        "SerializedTracking" => "This variant is tracked by piece, which the Shopify sync does not carry.",
        "NoInventoryRecord" => "Shopify has no inventory record for this variant at the selected locations.",
        "ReadFailed" => "The Shopify quantities could not be read.",
        _ => "The Shopify quantity could not be verified.",
    };
}
