using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class DashboardSummaryBuilderTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 9, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly s_today = new(2026, 12, 9); // a Wednesday
    private static readonly Guid s_cut = Guid.NewGuid();
    private static readonly Guid s_glue = Guid.NewGuid();
    private static readonly Guid s_finish = Guid.NewGuid();
    private static readonly IReadOnlyList<StageOption> s_stages = [new(s_cut, "Cut"), new(s_glue, "Glue Up"), new(s_finish, "Finish")];

    [Theory]
    [InlineData("2026-12-07", "2026-12-07", "2026-12-13")] // Monday
    [InlineData("2026-12-09", "2026-12-07", "2026-12-13")] // Wednesday
    [InlineData("2026-12-13", "2026-12-07", "2026-12-13")] // Sunday is the last day of the week
    [InlineData("2026-12-14", "2026-12-14", "2026-12-20")] // the next Monday starts a new week
    [InlineData("2027-01-01", "2026-12-28", "2027-01-03")] // the week spans a year boundary
    public void WeekOf_Date_IsMondayToSunday(string day, string start, string end)
    {
        (DateOnly weekStart, DateOnly weekEnd) = DashboardSummaryBuilder.WeekOf(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal((DateOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(end, System.Globalization.CultureInfo.InvariantCulture)), (weekStart, weekEnd));
    }

    [Fact]
    public void Build_OrdersDueThisWeek_CountsOpenOrdersShippingMondayToSundayOnly()
    {
        FaireOrderResponse[] orders =
        [
            Order("A", new DateOnly(2026, 12, 7)),
            Order("B", new DateOnly(2026, 12, 13)),
            Order("C", new DateOnly(2026, 12, 6)),
            Order("D", new DateOnly(2026, 12, 14)),
            Order("E", new DateOnly(2026, 12, 10)) with { ShippedAtUtc = s_now },
        ];

        DashboardSummary summary = DashboardSummaryBuilder.Build([], orders, s_today, null, s_now);

        Assert.Equal(2, summary.OrdersDueThisWeek);
        Assert.Equal(["C", "A", "B", "D"], summary.Deadlines.Select(entry => entry.Title.Replace("Faire order ", string.Empty, StringComparison.Ordinal)));
        Assert.True(summary.Deadlines[0].IsOverdue);
        Assert.DoesNotContain(summary.Deadlines, entry => entry.Title.EndsWith(" E", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_UnavailableData_IsNullNotZero()
    {
        DashboardSummary summary = DashboardSummaryBuilder.Build(null, null, s_today, null, s_now);

        Assert.Null(summary.OrdersDueThisWeek);
        Assert.Null(summary.UnitsInProduction);
        Assert.Null(summary.ReadyUnits);
        Assert.Null(summary.WaitingUnits);
        Assert.Empty(summary.Deadlines);
    }

    [Fact]
    public void Build_LinesFromSeveralBatchesOfOneOrder_MakeOneDeadlineWithTheirUnits()
    {
        FaireOrderResponse order = Order("FA-1", new DateOnly(2026, 12, 11), units: 9);
        BoardBatch first = Batch(order, Line(4, s_cut), Line(2, s_glue, waitUntil: s_now.AddHours(1)));
        BoardBatch second = Batch(order, Line(3, s_finish));

        DashboardSummary summary = DashboardSummaryBuilder.Build(Rows(first, second), [order], s_today, null, s_now);

        DeadlineEntry entry = Assert.Single(summary.Deadlines);
        Assert.Equal(("Faire order FA-1", DashboardSummaryBuilder.ShipsByLabel, 9), (entry.Title, entry.DateLabel, entry.OrderedUnits));
        Assert.Equal((9, 4, 2, 3), (entry.Progress.InProduction, entry.Progress.Ready, entry.Progress.Waiting, entry.Progress.AtLastStage));
        Assert.Equal(["Cut", "Glue Up", "Finish"], entry.Progress.Stages);
        Assert.Equal($"order-planning/faire/{order.Id:D}", entry.Href);
    }

    [Fact]
    public void Build_SeparateOrdersOnTheSameDateAndSku_StaySeparate()
    {
        DateOnly ship = new(2026, 12, 11);
        FaireOrderResponse a = Order("FA-1", ship);
        FaireOrderResponse b = Order("FA-2", ship);

        DashboardSummary summary = DashboardSummaryBuilder.Build(Rows(Batch(a, Line(1, s_cut)), Batch(b, Line(1, s_cut))), [a, b], s_today, null, s_now);

        Assert.Equal(["Faire order FA-1", "Faire order FA-2"], summary.Deadlines.Select(entry => entry.Title));
        Assert.All(summary.Deadlines, entry => Assert.Equal(1, entry.Progress.InProduction));
    }

    [Fact]
    public void Build_StockWork_UsesTheTargetDateAndNotesTheNextMarketOnlyForStock()
    {
        FaireOrderResponse order = Order("FA-1", new DateOnly(2026, 12, 11));
        BoardBatch forOrder = Batch(order, Line(1, s_cut)) with { TargetDate = new DateOnly(2026, 12, 10) };
        BoardBatch stock = Batch(null, Line(5, s_cut)) with { TargetDate = new DateOnly(2026, 12, 12) };
        DashboardEventResponse market = Market("Spring Market", new DateTimeOffset(2026, 12, 13, 17, 0, 0, TimeSpan.Zero), "Accepted");

        DashboardSummary summary = DashboardSummaryBuilder.Build(Rows(forOrder, stock), [order], s_today, market, s_now);

        DeadlineEntry stockEntry = summary.Deadlines.Single(entry => entry.Kind == DeadlineKind.Stock);
        Assert.Equal((DashboardSummaryBuilder.TargetLabel, new DateOnly(2026, 12, 12)), (stockEntry.DateLabel, stockEntry.Date!.Value));
        Assert.StartsWith("Before Spring Market", stockEntry.MarketNote, StringComparison.Ordinal);
        Assert.Equal(QueueLinks.Href(order: ProductionQueueBuilder.StockOrderKey), stockEntry.Href);
        DeadlineEntry orderEntry = summary.Deadlines.Single(entry => entry.Kind == DeadlineKind.CustomerOrder);
        Assert.Null(orderEntry.MarketNote);
        Assert.Equal(new DateOnly(2026, 12, 11), orderEntry.Date);
    }

    [Fact]
    public void Build_UnitCounts_FollowTheQueueReadinessRules()
    {
        BoardBatch batch = Batch(null, Line(4, s_cut), Line(2, s_glue, waitUntil: s_now.AddMinutes(30)), Line(3, s_finish), Line(1, Guid.NewGuid()));

        DashboardSummary summary = DashboardSummaryBuilder.Build(Rows(batch), [], s_today, null, s_now);
        DashboardSummary later = DashboardSummaryBuilder.Build(Rows(batch, at: s_now.AddMinutes(31)), [], s_today, null, s_now.AddMinutes(31));

        Assert.Equal((10, 4, 2), (summary.UnitsInProduction, summary.ReadyUnits, summary.WaitingUnits));
        Assert.Equal((10, 6, 0), (later.UnitsInProduction, later.ReadyUnits, later.WaitingUnits));
        Assert.Equal([QueueReadiness.Blocked, QueueReadiness.Ready, QueueReadiness.AtLastStage, QueueReadiness.Waiting], summary.Actions.Select(action => action.Row.Readiness));
        Assert.Equal("Advance to Glue Up", summary.Actions[1].Action);
        Assert.Equal(QueueLinks.Href(QueueQuickFilter.ReadyToAdvance, line: summary.Actions[1].Row.Line.LineId), summary.Actions[1].Href);
    }

    [Fact]
    public void ChooseMarkets_NextConfirmedAndTheFollowingEventMarkedByStatus()
    {
        DashboardEventResponse applied = Market("Applied fair", s_now.AddDays(2), "Applied");
        DashboardEventResponse accepted = Market("Holiday market", s_now.AddDays(4), "Accepted");
        DashboardEventResponse planned = Market("Spring fair", s_now.AddDays(9), "Planned");

        MarketChoice choice = DashboardSummaryBuilder.ChooseMarkets([planned, accepted, applied]);
        MarketChoice tentativeOnly = DashboardSummaryBuilder.ChooseMarkets([planned, applied]);

        Assert.Equal(("Holiday market", "Spring fair"), (choice.Next?.Name, choice.Following?.Name));
        Assert.Null(tentativeOnly.Next);
        Assert.Equal("Applied fair", tentativeOnly.Following?.Name);
    }

    [Fact]
    public void FormatHours_UsesTheMarketTimezoneAndLabelsItWhenTheViewerDiffers()
    {
        DateTimeOffset start = new(2026, 12, 13, 17, 0, 0, TimeSpan.Zero); // 9:00 in Los Angeles
        DateTimeOffset end = start.AddHours(6);
        TimeZoneInfo losAngeles = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        TimeZoneInfo newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

        string local = MarketTime.FormatHours(start, end, "America/Los_Angeles", losAngeles);
        string away = MarketTime.FormatHours(start, end, "America/Los_Angeles", newYork);
        DateOnly lateEvening = DashboardSummaryBuilder.LocalStartDate(Market("Late", new DateTimeOffset(2026, 12, 14, 6, 30, 0, TimeSpan.Zero), "Accepted"));

        Assert.DoesNotContain("time)", local, StringComparison.Ordinal);
        Assert.EndsWith("(Los Angeles time)", away, StringComparison.Ordinal);
        Assert.Contains("13", local, StringComparison.Ordinal);
        Assert.Equal(new DateOnly(2026, 12, 13), lateEvening);
    }

    private static FaireOrderResponse Order(string number, DateOnly ship, int units = 1) =>
        new(Guid.NewGuid(), number, ship.AddDays(-10), ship, [new FaireOrderLineResponse(Guid.NewGuid(), "SKU", "Board", units, 10m, null, null, "e")]);

    private static DashboardEventResponse Market(string name, DateTimeOffset start, string status) => new()
    {
        EventId = Guid.NewGuid(),
        Name = name,
        Timezone = "America/Los_Angeles",
        StartInstant = start,
        EndInstant = start.AddHours(6),
        Status = status,
        Link = "x",
    };

    private static BoardBatch Batch(FaireOrderResponse? order, params BoardLine[] lines)
    {
        Guid batchId = Guid.NewGuid();
        BoardLine[] owned = [.. lines.Select(line => line with { BatchId = batchId })];
        return new BoardBatch(
            batchId, Guid.Empty, "Boards", "Planned", 0, null, owned.Sum(line => line.Quantity), 0, false, false, owned, s_stages,
            SourceOrderLabel: order is null ? null : "Faire order " + order.OrderNumber,
            SourceOrderId: order?.Id,
            SourceOrderChannel: order is null ? null : "Faire");
    }

    private static IReadOnlyList<QueueRow> Rows(params BoardBatch[] batches) => Rows(batches, s_now);

    private static IReadOnlyList<QueueRow> Rows(BoardBatch batch, DateTimeOffset at) => Rows([batch], at);

    private static IReadOnlyList<QueueRow> Rows(BoardBatch[] batches, DateTimeOffset at)
    {
        BoardBatch[] dated = [.. batches.Select(batch => batch with { OpenLines = [.. batch.OpenLines.Select(line => line with { TargetDate = batch.TargetDate })] })];
        return ProductionQueueBuilder.Build(new WorkshopBoardView([], dated), new Dictionary<Guid, ProductInfo>(), at);
    }

    private static BoardLine Line(int quantity, Guid stageId, DateTimeOffset? waitUntil = null)
    {
        int index = s_stages.ToList().FindIndex(stage => stage.StageId == stageId);
        StageOption? next = index >= 0 && index + 1 < s_stages.Count ? s_stages[index + 1] : null;
        string name = index >= 0 ? s_stages[index].Name : WorkshopBoardBuilder.RemovedStageName;
        return new BoardLine(Guid.Empty, Guid.NewGuid(), "Board", quantity, stageId, name, next?.StageId, next?.Name, waitUntil, "e", 0, null, false, false, false, Guid.NewGuid());
    }
}
