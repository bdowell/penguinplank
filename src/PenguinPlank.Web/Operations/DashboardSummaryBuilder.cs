using System.Globalization;
using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Contracts.Wholesale;

namespace PenguinPlank.Web.Operations;

/// <summary>Whether a deadline is a customer order's or production made for stock.</summary>
public enum DeadlineKind
{
    /// <summary>A customer order; its deadline is the ship-by date.</summary>
    CustomerOrder,

    /// <summary>Production not linked to an order; its deadline is the batch target date.</summary>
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

/// <summary>One entry of Upcoming deadlines: a customer order, or stock production due on one date.</summary>
/// <param name="Key">A stable key.</param>
/// <param name="Kind">Customer order or stock.</param>
/// <param name="Title">For example "Faire order FA-1001" or "Stock: Bread Board, Tray".</param>
/// <param name="Detail">Secondary text, for example the linked Shopify order, or <see langword="null"/>.</param>
/// <param name="DateLabel">"Ships by" for a customer order, "Target" for production.</param>
/// <param name="Date">The deadline, or <see langword="null"/> when undated.</param>
/// <param name="IsOverdue">Whether the deadline has passed.</param>
/// <param name="OrderedUnits">The units still to ship on a customer order, or <see langword="null"/> for stock work.</param>
/// <param name="Progress">The production behind the entry.</param>
/// <param name="Href">The order's planning page or the filtered Workshop queue.</param>
/// <param name="MarketNote">For stock work due before the next market, for example "Before Spring Market, Sat 14 Mar".</param>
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
    string Href,
    string? MarketNote);

/// <summary>One actionable production line for the dashboard.</summary>
/// <param name="Row">The queue row.</param>
/// <param name="Action">What to do, for example "Advance to Glue Up" or "Waiting, 1 h 20 min".</param>
/// <param name="Href">The Workshop queue filtered to the line's state, with the line open.</param>
public sealed record NextActionItem(QueueRow Row, string Action, string Href);

/// <summary>The dashboard's counts and lists. A <see langword="null"/> count means its data could not be read, not zero.</summary>
/// <param name="WeekStart">The first day (Monday) of the current week in the business timezone.</param>
/// <param name="WeekEnd">The last day (Sunday) of the current week.</param>
/// <param name="OrdersDueThisWeek">Open orders with a ship-by date in the current week.</param>
/// <param name="UnitsInProduction">Units on open production lines.</param>
/// <param name="ReadyUnits">Units that can advance now.</param>
/// <param name="WaitingUnits">Units whose wait is still running.</param>
/// <param name="Deadlines">Every deadline entry, overdue first, then by date, undated last.</param>
/// <param name="Actions">Every actionable line: blocked, then ready and complete-batch work by target date, then waiting by ready time.</param>
public sealed record DashboardSummary(
    DateOnly WeekStart,
    DateOnly WeekEnd,
    int? OrdersDueThisWeek,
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

    /// <summary>Builds the summary.</summary>
    /// <param name="rows">The production queue rows, or <see langword="null"/> when production could not be read.</param>
    /// <param name="orders">Every stored order, shipped ones included, or <see langword="null"/> when orders could not be read.</param>
    /// <param name="today">Today in the business timezone.</param>
    /// <param name="nextMarket">The next market, which stock work may be due before, or <see langword="null"/>.</param>
    /// <param name="now">The current instant, for wait times.</param>
    /// <returns>The summary.</returns>
    public static DashboardSummary Build(
        IReadOnlyList<QueueRow>? rows,
        IReadOnlyList<FaireOrderResponse>? orders,
        DateOnly today,
        DashboardEventResponse? nextMarket,
        DateTimeOffset now)
    {
        (DateOnly weekStart, DateOnly weekEnd) = WeekOf(today);
        FaireOrderResponse[]? open = orders is null ? null : [.. orders.Where(order => order.ShippedAtUtc is null)];
        int? dueThisWeek = open?.Count(order => order.ShipDate >= weekStart && order.ShipDate <= weekEnd);
        IReadOnlyList<QueueRow> production = rows ?? [];

        return new DashboardSummary(
            weekStart,
            weekEnd,
            dueThisWeek,
            rows?.Sum(row => row.Line.Quantity),
            rows?.Where(row => row.Readiness == QueueReadiness.Ready).Sum(row => row.Line.Quantity),
            rows?.Where(row => row.Readiness == QueueReadiness.Waiting).Sum(row => row.Line.Quantity),
            BuildDeadlines(production, orders, open, today, nextMarket),
            BuildActions(production, now));
    }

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

    /// <summary>Gets a market's start date as a calendar date in its own timezone.</summary>
    /// <param name="market">The market.</param>
    /// <returns>The local start date.</returns>
    public static DateOnly LocalStartDate(DashboardEventResponse market)
    {
        ArgumentNullException.ThrowIfNull(market);
        return DateOnly.FromDateTime(MarketTime.ToLocal(market.StartInstant, market.Timezone).DateTime);
    }

    private static List<DeadlineEntry> BuildDeadlines(
        IReadOnlyList<QueueRow> rows,
        IReadOnlyList<FaireOrderResponse>? orders,
        IReadOnlyList<FaireOrderResponse>? open,
        DateOnly today,
        DashboardEventResponse? nextMarket)
    {
        List<DeadlineEntry> entries = [];
        Dictionary<Guid, FaireOrderResponse> ordersById = orders?.ToDictionary(order => order.Id) ?? [];
        HashSet<Guid> listed = [];

        // Every open customer order is one entry, whether or not production has started for it.
        foreach (FaireOrderResponse order in open ?? [])
        {
            listed.Add(order.Id);
            QueueRow[] mine = [.. rows.Where(row => row.Batch.SourceOrderId == order.Id)];
            entries.Add(OrderEntry(order, mine, today));
        }

        // Production for an order that is not in the open list (shipped, or orders unavailable) is still shown, by its label.
        foreach (IGrouping<string, QueueRow> group in rows
            .Where(row => row.Batch.SourceOrderLabel is not null && !(row.Batch.SourceOrderId is Guid id && listed.Contains(id)))
            .GroupBy(row => row.Batch.SourceOrderId?.ToString("N") ?? row.Batch.SourceOrderLabel!, StringComparer.Ordinal))
        {
            QueueRow first = group.First();
            FaireOrderResponse? known = first.Batch.SourceOrderId is Guid orderId ? ordersById.GetValueOrDefault(orderId) : null;
            DateOnly? target = group.Min(row => row.Line.TargetDate);
            entries.Add(new DeadlineEntry(
                "order-" + group.Key,
                DeadlineKind.CustomerOrder,
                first.Batch.SourceOrderLabel!,
                known?.ShippedAtUtc is not null ? "Order already shipped" : orders is null ? "Ship-by date unavailable" : null,
                TargetLabel,
                target,
                target is DateOnly date && date < today,
                null,
                ProgressOf(group),
                QueueLinks.Href(order: first.Batch.SourceOrderLabel),
                null));
        }

        // Stock work is grouped by its target date, so several batches due together read as one entry.
        DateOnly? marketDate = nextMarket is null ? null : LocalStartDate(nextMarket);
        foreach (IGrouping<DateOnly?, QueueRow> group in rows.Where(row => row.Batch.SourceOrderLabel is null).GroupBy(row => row.Line.TargetDate))
        {
            DateOnly? target = group.Key;
            string products = string.Join(", ", group.Select(row => row.ProductName).Distinct(StringComparer.OrdinalIgnoreCase).Take(3));
            int productCount = group.Select(row => row.ProductName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            string? note = nextMarket is not null && marketDate is DateOnly market && target is DateOnly due && due <= market
                ? $"Before {nextMarket.Name}, {market.ToString("ddd d MMM", CultureInfo.CurrentCulture)}"
                : null;
            entries.Add(new DeadlineEntry(
                "stock-" + (target?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ?? "undated"),
                DeadlineKind.Stock,
                "Stock: " + products + (productCount > 3 ? $" +{productCount - 3} more" : string.Empty),
                null,
                TargetLabel,
                target,
                target is DateOnly date && date < today,
                null,
                ProgressOf(group),
                QueueLinks.Href(order: ProductionQueueBuilder.StockOrderKey),
                note));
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

    private static DeadlineEntry OrderEntry(FaireOrderResponse order, IReadOnlyList<QueueRow> rows, DateOnly today) =>
        new(
            "order-" + order.Id.ToString("N"),
            DeadlineKind.CustomerOrder,
            PenguinPlank.Web.Fulfillment.OrderSources.ChannelName(order) + " order " + order.OrderNumber,
            string.IsNullOrWhiteSpace(order.ShopifyOrderReference) ? null : "Shopify order " + order.ShopifyOrderReference,
            ShipsByLabel,
            order.ShipDate,
            order.ShipDate < today,
            order.Lines.Sum(line => line.Quantity),
            ProgressOf(rows),
            $"order-planning/faire/{order.Id:D}",
            null);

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
