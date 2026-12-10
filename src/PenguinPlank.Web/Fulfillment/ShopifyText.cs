using System.Globalization;
using PenguinPlank.Contracts.Fulfillment;

namespace PenguinPlank.Web.Fulfillment;

/// <summary>Readable text for Shopify order states.</summary>
public static class ShopifyText
{
    /// <summary>Turns a Shopify enum value such as PARTIALLY_FULFILLED into "Partially fulfilled".</summary>
    /// <param name="status">The value.</param>
    /// <returns>The text, or "Unknown".</returns>
    public static string Status(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return "Unknown";
        }

        string words = status.Trim().Replace('_', ' ').ToLowerInvariant();
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>Describes an order's deadline and where it came from.</summary>
    /// <param name="order">The order.</param>
    /// <returns>For example "Ships by 12/14/2026 (Shopify fulfill-by date)".</returns>
    public static string Deadline(ShopifyOrderResponse order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order.ShopifyShipBy is DateOnly shopify
            ? $"Ships by {shopify.ToString("d", CultureInfo.CurrentCulture)} (Shopify fulfill-by date)"
            : order.PlanningShipBy is DateOnly planning
                ? $"Ships by {planning.ToString("d", CultureInfo.CurrentCulture)} (planning date you entered)"
                : "No deadline";
    }

    /// <summary>Lists what about an order needs the owner's review.</summary>
    /// <param name="order">The order.</param>
    /// <returns>One sentence per item; empty when nothing needs review.</returns>
    public static IReadOnlyList<string> ReviewItems(ShopifyOrderResponse order)
    {
        ArgumentNullException.ThrowIfNull(order);
        List<string> items = [];
        if (order.Closure != "Open")
        {
            items.Add($"{Status(order.Closure)} in Shopify; it is no longer planned.");
        }

        if (order.IsPaymentPending)
        {
            items.Add($"Payment is {Status(order.FinancialStatus).ToLowerInvariant()} in Shopify.");
        }

        if (order.HoldReason is string hold)
        {
            items.Add($"On hold in Shopify: {Status(hold).ToLowerInvariant()}.");
        }

        int elsewhere = order.Lines.Sum(line => line.RemainingElsewhere);
        switch (order.Location)
        {
            case "Elsewhere":
                items.Add("Assigned to another Shopify location, so it is not planned here.");
                break;
            case "Mixed":
                items.Add($"{elsewhere} {(elsewhere == 1 ? "unit is" : "units are")} assigned to another Shopify location and not planned here.");
                break;
            case "Unverified":
                items.Add("Its Shopify location could not be checked, so all unfulfilled units are assumed to be the workshop's.");
                break;
        }

        int unmatched = order.Lines.Count(line => line.VariantId is null && line.RemainingAtWorkshop > 0);
        if (unmatched > 0)
        {
            items.Add($"{unmatched} {(unmatched == 1 ? "line is" : "lines are")} not matched to a catalog product.");
        }

        items.AddRange(order.ProductionNotes);
        return items;
    }
}
