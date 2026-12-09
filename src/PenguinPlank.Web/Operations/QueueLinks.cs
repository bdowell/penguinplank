using System.Globalization;

namespace PenguinPlank.Web.Operations;

/// <summary>Builds links into the Workshop production queue with its filters applied, and reads them back.</summary>
public static class QueueLinks
{
    private const string ReadyValue = "ready";
    private const string WaitingValue = "waiting";

    /// <summary>Reads the quick filter of a link.</summary>
    /// <param name="value">The <c>show</c> query value.</param>
    /// <returns>The quick filter; anything unknown shows everything.</returns>
    public static QueueQuickFilter ParseQuick(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "READY" => QueueQuickFilter.ReadyToAdvance,
        "WAITING" => QueueQuickFilter.Waiting,
        _ => QueueQuickFilter.All,
    };

    /// <summary>Builds a link to the production queue.</summary>
    /// <param name="quick">The quick filter.</param>
    /// <param name="order">An order filter value (an order label, or <see cref="ProductionQueueBuilder.StockOrderKey"/>), or <see langword="null"/>.</param>
    /// <param name="line">A line to open in the details panel, or <see langword="null"/>.</param>
    /// <returns>The relative link.</returns>
    public static string Href(QueueQuickFilter quick = QueueQuickFilter.All, string? order = null, Guid? line = null)
    {
        List<string> parts = [];
        if (quick == QueueQuickFilter.ReadyToAdvance)
        {
            parts.Add("show=" + ReadyValue);
        }
        else if (quick == QueueQuickFilter.Waiting)
        {
            parts.Add("show=" + WaitingValue);
        }

        if (!string.IsNullOrWhiteSpace(order))
        {
            parts.Add("order=" + Uri.EscapeDataString(order));
        }

        if (line is Guid lineId)
        {
            parts.Add("line=" + lineId.ToString("D", CultureInfo.InvariantCulture));
        }

        return parts.Count == 0 ? OperationsRoutes.Workshop : OperationsRoutes.Workshop + "?" + string.Join("&", parts);
    }
}
