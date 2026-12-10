using System.Globalization;
using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Contracts.Wholesale;

namespace PenguinPlank.Web.Operations;

/// <summary>What a deadline is for.</summary>
public enum DeadlineKind
{
    /// <summary>A customer order; its deadline is the ship-by date.</summary>
    CustomerOrder,

    /// <summary>Stock production linked to an Event; its deadline is the production target, or the Event date when none was entered.</summary>
    EventPreparation,

    /// <summary>Stock production not linked to an order or Event; its deadline is the batch target date.</summary>
    Stock,
}

/// <summary>The production behind a deadline, in units, from the same queue rows the Workshop shows.</summary>
/// <param name="InProduction">The units on open production lines.</param>
/// <param name="Ready">The units that can advance now.</param>
/// <param name="Waiting">The units whose wait is still running.</param>
/// <param name="AtLastStage">The units at their batch's last stage, ready for completion.</param>
/// <param name="Blocked">The units that need a stage correction.</param>
/// <param name="Stages">The current stages, in workflow order.</param>
public sealed record DeadlineProgress(int InProduction, int Ready, int Waiting, int AtLastStage, int Blocked, IReadOnlyList<string> Stages)
{
    /// <summary>Gets progress with no production.</summary>
    public static DeadlineProgress None { get; } = new(0, 0, 0, 0, 0, []);
}

/// <summary>One entry of Upcoming deadlines: a customer order, an Event's preparation, or stock production due on one date.</summary>
/// <param name="Key">A stable key.</param>
/// <param name="Kind">What the deadline is for.</param>
/// <param name="Title">For example "Cedar &amp; Pine · Faire order FA-1001", "For Spring Market" or "Stock: Bread Board".</param>
/// <param name="Detail">Secondary text, or <see langword="null"/>.</param>
/// <param name="DateLabel">"Ships by", "Target" or "Event date".</param>
/// <param name="Date">The deadline, or <see langword="null"/> when undated.</param>
/// <param name="IsOverdue">Whether the deadline has passed.</param>
/// <param name="OrderedUnits">The units still to ship on a customer order, or <see langword="null"/>.</param>
/// <param name="Progress">The production behind the entry.</param>
/// <param name="Href">The page the title opens, or <see langword="null"/> when the role has none for it.</param>
/// <param name="ProductionHref">The Workshop queue filtered to this entry's production, or <see langword="null"/> when there is none.</param>
public sealed record DeadlineEntry(
    string Key,
    DeadlineKind Kind,
    string Title,
    string? Detail,
    string DateLabel,
    DateOnly? Date,
    bool IsOverdue,
    int? OrderedUnits,
    DeadlineProgress Progress,
    string? Href,
    string? ProductionHref);

/// <summary>One actionable production line for the dashboard.</summary>
/// <param name="Row">The queue row.</param>
/// <param name="Action">What to do, for example "Advance to Glue Up" or "Waiting, 1 h 20 min".</param>
/// <param name="Href">The Workshop queue filtered to the line's state, with the line open.</param>
public sealed record NextActionItem(QueueRow Row, string Action, string Href);

/// <summary>The dashboard's counts and lists. A <see langword="null"/> count means its data could not be read, not zero.</summary>
/// <param name="WeekStart">The first day (Monday) of the current week in the business timezone.</param>
/// <param name="WeekEnd">The last day (Sunday) of the current week.</param>
/// <param name="OrdersDueThisWeek">Open orders with a ship-by date in the current week, all channels.</param>
/// <param name="OrderChannels">The channels the order figures cover, for example "Faire".</param>
/// <param name="UnitsInProduction">Units on open production lines.</param>
/// <param name="ReadyUnits">Units that can advance now.</param>
/// <param name="WaitingUnits">Units whose wait is still running.</param>
/// <param name="Deadlines">Every deadline entry, overdue first, then by date, undated last.</param>
/// <param name="Actions">Every actionable line: blocked, then ready and complete-batch work by target date, then waiting by ready time.</param>
public sealed record DashboardSummary(
    DateOnly WeekStart,
    DateOnly WeekEnd,
    int? OrdersDueThisWeek,
    IReadOnlyList<string> OrderChannels,
    int? UnitsInProduction,
    int? ReadyUnits,
    int? WaitingUnits,
    IReadOnlyList<DeadlineEntry> Deadlines,
    IReadOnlyList<NextActionItem> Actions);

/// <summary>The markets the dashboard shows.</summary>
/// <param name="Next">The nearest confirmed market (accepted or in progress), or <see langword="null"/>.</param>
/// <param name="Following">The market after it, confirmed or tentative, or the first tentative one when none is confirmed.</param>
public sealed record MarketChoice(DashboardEventResponse? Next, DashboardEventResponse? Following);

/// <summary>Builds the dashboard from the production queue, the open orders and the upcoming markets, without I/O.</summary>
public static class DashboardSummaryBuilder
{
    /// <summary>The label of a customer order's deadline.</summary>
    public const string ShipsByLabel = "Ships by";

    /// <summary>The label of a production target date.</summary>
    public const string TargetLabel = "Target";

    /// <summary>The label of a deadline that is an Event's date because no production deadline was entered.</summary>
    public const string EventDateLabel = "Event date";

    /// <summary>The order channel imported today. Others (Shopify, Etsy) appear here once their orders are imported.</summary>
    public const string FaireChannel = "Faire";

    private static readonly string[] s_confirmedStatuses = ["Accepted", "InProgress"];

    /// <summary>Gets the Monday-to-Sunday week that contains a date.</summary>
    /// <param name="today">The date.</param>
    /// <returns>The first and last day of the week.</returns>
    public static (DateOnly Start, DateOnly End) WeekOf(DateOnly today)
    {
        int sinceMonday = ((int)today.DayOfWeek + 6) % 7;
        DateOnly start = today.AddDays(-sinceMonday);
        return (start, start.AddDays(6));
    }

    /// <summary>Formats a week range compactly, for example "Dec 7–13" or "Nov 30–Dec 6".</summary>
    /// <param name="start">The first day.</param>
    /// <param name="end">The last day.</param>
    /// <returns>The text.</returns>
    public static string WeekRange(DateOnly start, DateOnly end)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        string first = start.ToString("MMM d", culture);
        string last = start.Month == end.Month ? end.ToString("%d", culture) : end.ToString("MMM d", culture);
        return start.Year == end.Year ? $"{first}–{last}" : $"{first}, {start.Year}–{end.ToString("MMM d, yyyy", culture)}";
    }

    /// <summary>Gets the orders label for the channels covered, for example "Faire orders".</summary>
    /// <param name="channels">The channels.</param>
    /// <returns>The label.</returns>
    public static string OrdersLabel(IReadOnlyList<string> channels)
    {
        ArgumentNullException.ThrowIfNull(channels);
        return (channels.Count == 0 ? FaireChannel : string.Join(" and ", channels)) + " orders";
    }

    /// <summary>Builds the summary.</summary>
    /// <param name="rows">The production queue rows, or <see langword="null"/> when production could not be read.</param>
    /// <param name="orders">The open orders' deadlines, or <see langword="null"/> when they could not be read.</param>
    /// <param name="today">Today in the business timezone.</param>
    /// <param name="canOpenOrders">Whether the role can open the order planning pages (Owner); otherwise orders link to their production.</param>
    /// <param name="now">The current instant, for wait times.</param>
    /// <returns>The summary.</returns>
    public static DashboardSummary Build(
        IReadOnlyList<QueueRow>? rows,
        IReadOnlyList<OrderDeadlineResponse>? orders,
        DateOnly today,
        bool canOpenOrders,
        DateTimeOffset now)
    {
        (DateOnly weekStart, DateOnly weekEnd) = WeekOf(today);
        int? dueThisWeek = orders?.Count(order => order.ShipDate >= weekStart && order.ShipDate <= weekEnd);
        string[] channels = orders is null ? [FaireChannel] : [.. orders.Select(order => order.Channel).Append(FaireChannel).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        IReadOnlyList<QueueRow> production = rows ?? [];

        return new DashboardSummary(
            weekStart,
            weekEnd,
            dueThisWeek,
            channels,
            rows?.Sum(row => row.Line.Quantity),
            rows?.Where(row => row.Readiness == QueueReadiness.Ready).Sum(row => row.Line.Quantity),
            rows?.Where(row => row.Readiness == QueueReadiness.Waiting).Sum(row => row.Line.Quantity),
            BuildDeadlines(production, orders, today, canOpenOrders),
            BuildActions(production, now));
    }

    /// <summary>Gets the title of a customer order: the retailer when known, then the channel and order number.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="orderNumber">The order number.</param>
    /// <param name="retailerName">The retailer, or <see langword="null"/>.</param>
    /// <returns>For example "Cedar &amp; Pine · Faire order FA-1001", or "Faire order FA-1001".</returns>
    public static string OrderTitle(string channel, string orderNumber, string? retailerName) =>
        string.IsNullOrWhiteSpace(retailerName) ? $"{channel} order {orderNumber}" : $"{retailerName} · {channel} order {orderNumber}";

    /// <summary>Picks the markets to show.</summary>
    /// <param name="events">The upcoming, not canceled or closed events, soonest first.</param>
    /// <returns>The nearest confirmed market and the one after it.</returns>
    public static MarketChoice ChooseMarkets(IReadOnlyList<DashboardEventResponse> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        DashboardEventResponse[] ordered = [.. events.OrderBy(item => item.StartInstant).ThenBy(item => item.EventId)];
        DashboardEventResponse? next = ordered.FirstOrDefault(IsConfirmed);
        DashboardEventResponse? following = next is null
            ? ordered.FirstOrDefault()
            : ordered.FirstOrDefault(item => item.EventId != next.EventId && item.StartInstant >= next.StartInstant);
        return new MarketChoice(next, following);
    }

    /// <summary>Checks whether a market is confirmed: accepted or in progress. Planned and applied markets are tentative.</summary>
    /// <param name="market">The market.</param>
    /// <returns><see langword="true"/> when confirmed.</returns>
    public static bool IsConfirmed(DashboardEventResponse market)
    {
        ArgumentNullException.ThrowIfNull(market);
        return s_confirmedStatuses.Contains(market.Status, StringComparer.OrdinalIgnoreCase);
    }

    private static List<DeadlineEntry> BuildDeadlines(
        IReadOnlyList<QueueRow> rows,
        IReadOnlyList<OrderDeadlineResponse>? orders,
        DateOnly today,
        bool canOpenOrders)
    {
        List<DeadlineEntry> entries = [];
        HashSet<Guid> listed = [];

        // Every open customer order is one entry, whether or not production has started for it. Its batches are matched by
        // the stored order id, so two orders with the same date or SKU stay separate.
        foreach (OrderDeadlineResponse order in orders ?? [])
        {
            listed.Add(order.OrderId);
            QueueRow[] mine = [.. rows.Where(row => row.Batch.SourceOrderId == order.OrderId)];
            string? production = mine.Length > 0 ? QueueLinks.Href(order: mine[0].OrderKey) : null;
            entries.Add(new DeadlineEntry(
                "order-" + order.OrderId.ToString("N"),
                DeadlineKind.CustomerOrder,
                OrderTitle(order.Channel, order.OrderNumber, order.RetailerName),
                order.RetailerName is null ? "Retailer name not recorded" : null,
                ShipsByLabel,
                order.ShipDate,
                order.ShipDate < today,
                order.OrderedUnits,
                ProgressOf(mine),
                canOpenOrders && (string.Equals(order.Channel, FaireChannel, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(order.Channel, "Etsy", StringComparison.OrdinalIgnoreCase)) ? $"order-planning/faire/{order.OrderId:D}" : production,
                production));
        }

        // Production for an order that is not open (shipped, or orders unavailable) is still shown, by its label.
        foreach (IGrouping<string, QueueRow> group in rows
            .Where(row => row.Batch.SourceOrderLabel is not null && !(row.Batch.SourceOrderId is Guid id && listed.Contains(id)))
            // The Where above keeps only rows with an order label.
            .GroupBy(row => row.Batch.SourceOrderId?.ToString("N") ?? row.Batch.SourceOrderLabel!, StringComparer.Ordinal))
        {
            QueueRow first = group.First();
            DateOnly? target = group.Min(row => row.Line.TargetDate);
            string production = QueueLinks.Href(order: first.OrderKey);
            entries.Add(new DeadlineEntry(
                "order-" + group.Key,
                DeadlineKind.CustomerOrder,
                // Every row in the group has an order label (see the Where above).
                first.Batch.SourceOrderLabel!,
                orders is null ? "Ship-by date unavailable" : "Order is no longer open",
                TargetLabel,
                target,
                target is DateOnly date && date < today,
                null,
                ProgressOf(group),
                production,
                production));
        }

        // Stock prepared for an Event: one entry per Event, linked to it. The deadline is the entered production target, or
        // the Event date (labeled as such) when none was entered.
        foreach (IGrouping<Guid, QueueRow> group in rows
            .Where(row => row.Batch.SourceOrderLabel is null && row.Batch.Event is not null)
            // The Where above keeps only rows with an Event.
            .GroupBy(row => row.Batch.Event!.EventId))
        {
            // Every row in the group has an Event (see the Where above).
            BatchEventLink linked = group.First().Batch.Event!;
            QueueRow earliest = group.OrderBy(row => row.Line.TargetDate ?? DateOnly.MaxValue).First();
            DateOnly? target = earliest.Line.TargetDate;
            entries.Add(new DeadlineEntry(
                "event-" + linked.EventId.ToString("N"),
                DeadlineKind.EventPreparation,
                "For " + linked.Name,
                "Event on " + linked.Date.ToString("ddd d MMM", CultureInfo.CurrentCulture),
                earliest.Batch.TargetFromEvent ? EventDateLabel : TargetLabel,
                target,
                target is DateOnly date && date < today,
                null,
                ProgressOf(group),
                OperationsRoutes.Event(linked.EventId),
                QueueLinks.Href(order: ProductionQueueBuilder.EventKey(linked.EventId))));
        }

        // Other stock work is grouped by its target date, so several batches due together read as one entry.
        foreach (IGrouping<DateOnly?, QueueRow> group in rows
            .Where(row => row.Batch.SourceOrderLabel is null && row.Batch.Event is null)
            .GroupBy(row => row.Line.TargetDate))
        {
            DateOnly? target = group.Key;
            string[] products = [.. group.Select(row => row.ProductName).Distinct(StringComparer.OrdinalIgnoreCase)];
            string production = QueueLinks.Href(order: ProductionQueueBuilder.StockOrderKey);
            entries.Add(new DeadlineEntry(
                "stock-" + (target?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ?? "undated"),
                DeadlineKind.Stock,
                "Stock: " + string.Join(", ", products.Take(3)) + (products.Length > 3 ? $" +{products.Length - 3} more" : string.Empty),
                null,
                TargetLabel,
                target,
                target is DateOnly date && date < today,
                null,
                ProgressOf(group),
                production,
                production));
        }

        return
        [
            .. entries
                .OrderByDescending(entry => entry.IsOverdue)
                .ThenBy(entry => entry.Date is null)
                .ThenBy(entry => entry.Date)
                .ThenBy(entry => entry.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Key, StringComparer.Ordinal),
        ];
    }

    private static DeadlineProgress ProgressOf(IEnumerable<QueueRow> rows)
    {
        QueueRow[] all = [.. rows];
        if (all.Length == 0)
        {
            return DeadlineProgress.None;
        }

        int Units(QueueReadiness readiness) => all.Where(row => row.Readiness == readiness).Sum(row => row.Line.Quantity);
        return new DeadlineProgress(
            all.Sum(row => row.Line.Quantity),
            Units(QueueReadiness.Ready),
            Units(QueueReadiness.Waiting),
            Units(QueueReadiness.AtLastStage),
            Units(QueueReadiness.Blocked),
            [.. all.OrderBy(row => row.StageNumber).Select(row => row.Line.StageName).Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    private static List<NextActionItem> BuildActions(IReadOnlyList<QueueRow> rows, DateTimeOffset now)
    {
        IEnumerable<QueueRow> blocked = rows.Where(row => row.Readiness == QueueReadiness.Blocked);
        IEnumerable<QueueRow> workable = rows
            .Where(row => row.Readiness is QueueReadiness.Ready or QueueReadiness.AtLastStage)
            .OrderBy(row => row.Line.TargetDate is null)
            .ThenBy(row => row.Line.TargetDate)
            .ThenBy(row => row.Readiness == QueueReadiness.AtLastStage);
        IEnumerable<QueueRow> waiting = rows
            .Where(row => row.Readiness == QueueReadiness.Waiting)
            .OrderBy(row => row.Line.WaitUntilUtc)
            .ThenBy(row => row.Line.LineId);
        return [.. blocked.Concat(workable).Concat(waiting).Select(row => ToAction(row, now))];
    }

    private static NextActionItem ToAction(QueueRow row, DateTimeOffset now)
    {
        BoardLine line = row.Line;
        return row.Readiness switch
        {
            QueueReadiness.Blocked => new NextActionItem(row, "Blocked: stage no longer in the workflow. Correct the stage.", QueueLinks.Href(line: line.LineId)),
            QueueReadiness.AtLastStage => new NextActionItem(row, "Complete the batch", QueueLinks.Href(line: line.LineId)),
            QueueReadiness.Waiting => new NextActionItem(
                row,
                $"Waiting, {WaitDisplay.FormatRemaining(line.WaitUntilUtc!.Value - now)} left",
                QueueLinks.Href(QueueQuickFilter.Waiting, line: line.LineId)),
            _ => new NextActionItem(row, $"Advance to {line.NextStageName}", QueueLinks.Href(QueueQuickFilter.ReadyToAdvance, line: line.LineId)),
        };
    }
}

/// <summary>Converts and formats instants in a market's own timezone.</summary>
public static class MarketTime
{
    /// <summary>Converts an instant to a timezone, falling back to UTC when the zone is unknown.</summary>
    /// <param name="instant">The instant.</param>
    /// <param name="timezoneId">The IANA timezone, or <see langword="null"/>.</param>
    /// <returns>The local time.</returns>
    public static DateTimeOffset ToLocal(DateTimeOffset instant, string? timezoneId) =>
        TryFindZone(timezoneId) is TimeZoneInfo zone ? TimeZoneInfo.ConvertTime(instant, zone) : instant.ToUniversalTime();

    /// <summary>Formats a market's date and hours in its timezone, for example "Sat 14 Mar, 9:00 AM – 3:00 PM".</summary>
    /// <param name="start">The start.</param>
    /// <param name="end">The end, or <see langword="null"/>.</param>
    /// <param name="timezoneId">The market's timezone.</param>
    /// <param name="viewerZone">The viewer's timezone; a zone label is added when it differs from the market's.</param>
    /// <returns>The text.</returns>
    public static string FormatHours(DateTimeOffset start, DateTimeOffset? end, string? timezoneId, TimeZoneInfo viewerZone)
    {
        ArgumentNullException.ThrowIfNull(viewerZone);
        CultureInfo culture = CultureInfo.CurrentCulture;
        TimeZoneInfo? zone = TryFindZone(timezoneId);
        DateTimeOffset localStart = ToLocal(start, timezoneId);
        string text = localStart.ToString("ddd d MMM, ", culture) + localStart.ToString("t", culture);
        if (end is DateTimeOffset finish && finish > start)
        {
            DateTimeOffset localEnd = ToLocal(finish, timezoneId);
            text += localEnd.Date == localStart.Date
                ? " – " + localEnd.ToString("t", culture)
                : " – " + localEnd.ToString("ddd d MMM, ", culture) + localEnd.ToString("t", culture);
        }

        if (zone is null)
        {
            return text + " UTC";
        }

        bool sameOffset = viewerZone.GetUtcOffset(start) == zone.GetUtcOffset(start);
        return sameOffset ? text : $"{text} ({ZoneLabel(zone)} time)";
    }

    private static string ZoneLabel(TimeZoneInfo zone)
    {
        string id = zone.Id;
        int slash = id.LastIndexOf('/');
        return (slash >= 0 ? id[(slash + 1)..] : id).Replace('_', ' ');
    }

    private static TimeZoneInfo? TryFindZone(string? timezoneId)
    {
        if (string.IsNullOrWhiteSpace(timezoneId))
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timezoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }
}
