using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Operations;

/// <summary>What can happen next to a production line, following the existing stage and wait rules.</summary>
public enum QueueReadiness
{
    /// <summary>The line can move to its next stage now.</summary>
    Ready,

    /// <summary>A wait period (for example glue curing) is still running, so the line cannot advance yet.</summary>
    Waiting,

    /// <summary>The line is at its batch's last stage; the next step is completing the batch.</summary>
    AtLastStage,

    /// <summary>
    /// The line needs intervention before it can move: its stage is no longer one of the batch's stages, so it has no
    /// next stage and an Owner must correct it.
    /// </summary>
    Blocked,
}

/// <summary>The quick filters of the production queue.</summary>
public enum QueueQuickFilter
{
    /// <summary>Every line.</summary>
    All,

    /// <summary>Lines that can move to their next stage now.</summary>
    ReadyToAdvance,

    /// <summary>Lines whose wait period is still running.</summary>
    Waiting,
}

/// <summary>One production line in the queue, with its batch and product.</summary>
/// <param name="Line">The line.</param>
/// <param name="Batch">The batch the line belongs to.</param>
/// <param name="ProductName">The product name.</param>
/// <param name="VariantName">The variant name, usually its wood and size, or <see langword="null"/>.</param>
/// <param name="Sku">The SKU, or <see langword="null"/> when the variant is unknown.</param>
/// <param name="StageNumber">The 1-based position of the current stage in the batch's stages, or 0 when not started or unknown.</param>
/// <param name="StageCount">The number of stages the batch follows.</param>
/// <param name="Readiness">What can happen next.</param>
/// <param name="Wait">The wait state at the instant the queue was built.</param>
/// <param name="Wood">The variant's recorded wood composition, or empty when none is recorded.</param>
public sealed record QueueRow(
    BoardLine Line,
    BoardBatch Batch,
    string ProductName,
    string? VariantName,
    string? Sku,
    int StageNumber,
    int StageCount,
    QueueReadiness Readiness,
    WaitStatus Wait,
    IReadOnlyList<WoodComponentContract>? Wood = null)
{
    /// <summary>Gets the variant's recorded wood composition; empty when none is recorded.</summary>
    public IReadOnlyList<WoodComponentContract> Wood { get; init; } = Wood ?? [];

    /// <summary>Gets the order filter value of the row: the order label, or <see cref="ProductionQueueBuilder.StockOrderKey"/>.</summary>
    public string OrderKey => Batch.SourceOrderLabel ?? (Batch.Event is { } linked ? ProductionQueueBuilder.EventKey(linked.EventId) : ProductionQueueBuilder.StockOrderKey);
}

/// <summary>The filters of the production queue.</summary>
/// <param name="Quick">The quick filter.</param>
/// <param name="Search">Text matched against product, variant, SKU, workflow, stage and order.</param>
/// <param name="WorkflowId">Only this workflow, or <see langword="null"/>.</param>
/// <param name="Stage">Only lines at a stage with this name, or <see langword="null"/>.</param>
/// <param name="Order">Only lines for this order label, <see cref="ProductionQueueBuilder.StockOrderKey"/> for stock work, or <see langword="null"/>.</param>
public sealed record QueueFilter(
    QueueQuickFilter Quick = QueueQuickFilter.All,
    string? Search = null,
    Guid? WorkflowId = null,
    string? Stage = null,
    string? Order = null)
{
    /// <summary>Gets whether any filter other than the quick filter is set.</summary>
    public bool HasNarrowing => !string.IsNullOrWhiteSpace(Search) || WorkflowId is not null || Stage is not null || Order is not null;
}

/// <summary>The lines of one workflow at one stage.</summary>
/// <param name="Key">A stable key for the group.</param>
/// <param name="WorkflowName">The workflow name.</param>
/// <param name="StageName">The stage name.</param>
/// <param name="Units">The units in the group.</param>
/// <param name="Rows">The rows, in queue order.</param>
public sealed record QueueGroup(string Key, string WorkflowName, string StageName, int Units, IReadOnlyList<QueueRow> Rows);

/// <summary>A choice in a queue filter list.</summary>
/// <param name="Value">The filter value.</param>
/// <param name="Label">The text shown.</param>
public sealed record QueueOption(string Value, string Label);

/// <summary>
/// Builds the production queue from the workshop board: one row per open production line, sorted by the nearest target
/// date with undated work last, plus its filters, unit counts and grouping. Every count is in units, never lines.
/// </summary>
public static class ProductionQueueBuilder
{
    /// <summary>The order filter value of work made for stock rather than for an order.</summary>
    public const string StockOrderKey = "stock";

    /// <summary>The label of work made for stock.</summary>
    public const string StockLabel = "Stock";

    /// <summary>The prefix of the order filter value of work prepared for an Event.</summary>
    public const string EventKeyPrefix = "event:";

    /// <summary>Gets the order filter value of work prepared for an Event.</summary>
    /// <param name="eventId">The Event.</param>
    /// <returns>The filter value.</returns>
    public static string EventKey(Guid eventId) => EventKeyPrefix + eventId.ToString("D", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Builds the rows.</summary>
    /// <param name="view">The workshop board.</param>
    /// <param name="products">The product information by variant.</param>
    /// <param name="now">The current instant, which decides whether a wait is still running.</param>
    /// <returns>The rows in queue order.</returns>
    public static IReadOnlyList<QueueRow> Build(WorkshopBoardView view, IReadOnlyDictionary<Guid, ProductInfo> products, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(products);
        List<QueueRow> rows = [];
        foreach (BoardBatch batch in view.Batches)
        {
            foreach (BoardLine line in batch.OpenLines)
            {
                rows.Add(ToRow(batch, line, products, now));
            }
        }

        return
        [
            .. rows
                .OrderBy(row => row.Line.TargetDate is null)
                .ThenBy(row => row.Line.TargetDate)
                .ThenByDescending(row => row.Line.Priority)
                .ThenBy(row => row.ProductName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.VariantName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.Batch.BatchId)
                .ThenBy(row => row.Line.LineId),
        ];
    }

    /// <summary>Decides what can happen next to a line.</summary>
    /// <param name="line">The line.</param>
    /// <param name="now">The current instant.</param>
    /// <returns>The readiness.</returns>
    public static QueueReadiness ReadinessOf(BoardLine line, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (WaitDisplay.Describe(line.WaitUntilUtc, now).IsWaiting)
        {
            return QueueReadiness.Waiting;
        }

        return line.NextStageId is null ? QueueReadiness.AtLastStage : QueueReadiness.Ready;
    }

    /// <summary>Applies the filters.</summary>
    /// <param name="rows">The rows in queue order.</param>
    /// <param name="filter">The filters.</param>
    /// <returns>The matching rows, in the same order.</returns>
    public static IReadOnlyList<QueueRow> Apply(IReadOnlyList<QueueRow> rows, QueueFilter filter)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(filter);
        return [.. Narrow(rows, filter).Where(row => MatchesQuick(row, filter.Quick))];
    }

    /// <summary>Counts the units each quick filter would show, after the other filters.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="filter">The filters; its quick filter is ignored.</param>
    /// <returns>The units per quick filter.</returns>
    public static IReadOnlyDictionary<QueueQuickFilter, int> QuickUnits(IReadOnlyList<QueueRow> rows, QueueFilter filter)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(filter);
        QueueRow[] narrowed = [.. Narrow(rows, filter)];
        return Enum.GetValues<QueueQuickFilter>().ToDictionary(
            quick => quick,
            quick => narrowed.Where(row => MatchesQuick(row, quick)).Sum(row => row.Line.Quantity));
    }

    /// <summary>Groups rows by workflow, then by stage in workflow sequence. Only occupied stages appear.</summary>
    /// <param name="rows">The rows in queue order.</param>
    /// <returns>The groups.</returns>
    public static IReadOnlyList<QueueGroup> Group(IReadOnlyList<QueueRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return
        [
            .. rows
                .GroupBy(row => (row.Batch.WorkflowId, row.Line.StageId))
                .Select(group => (Group: group, First: group.First()))
                .OrderBy(entry => entry.First.Batch.WorkflowName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(entry => entry.First.Batch.WorkflowId)
                .ThenBy(entry => StageSortKey(entry.First))
                .Select(entry => new QueueGroup(
                    $"{entry.Group.Key.WorkflowId:N}-{entry.Group.Key.StageId?.ToString("N") ?? "none"}",
                    entry.First.Batch.WorkflowName,
                    entry.First.Line.StageName,
                    entry.Group.Sum(row => row.Line.Quantity),
                    [.. entry.Group])),
        ];
    }

    /// <summary>Lists the workflows in the queue.</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>The workflow choices by name.</returns>
    public static IReadOnlyList<QueueOption> WorkflowOptions(IReadOnlyList<QueueRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return
        [
            .. rows
                .GroupBy(row => row.Batch.WorkflowId)
                .Select(group => new QueueOption(group.Key.ToString("D"), group.First().Batch.WorkflowName))
                .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase),
        ];
    }

    /// <summary>Lists the stages that hold work, in workflow order, for one workflow or all of them.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="workflowId">The workflow to list, or <see langword="null"/> for all.</param>
    /// <returns>The stage choices.</returns>
    public static IReadOnlyList<QueueOption> StageOptions(IReadOnlyList<QueueRow> rows, Guid? workflowId)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return
        [
            .. rows
                .Where(row => workflowId is null || row.Batch.WorkflowId == workflowId)
                .OrderBy(row => StageSortKey(row))
                .Select(row => row.Line.StageName)
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .Select(name => new QueueOption(name, name)),
        ];
    }

    /// <summary>Lists the orders in the queue, with stock work as its own choice.</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>The order choices: orders by label, then stock.</returns>
    public static IReadOnlyList<QueueOption> OrderOptions(IReadOnlyList<QueueRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<QueueOption> options =
        [
            .. rows
                .Select(row => row.Batch.SourceOrderLabel)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .Select(label => new QueueOption(label, label)),
        ];
        options.AddRange(rows
            .Where(row => row.Batch.SourceOrderLabel is null && row.Batch.Event is not null)
            // The Where above keeps only rows with an Event.
            .Select(row => row.Batch.Event!)
            .DistinctBy(linked => linked.EventId)
            .OrderBy(linked => linked.Date)
            .Select(linked => new QueueOption(EventKey(linked.EventId), "For " + linked.Name)));
        if (rows.Any(row => row.Batch.SourceOrderLabel is null && row.Batch.Event is null))
        {
            options.Add(new QueueOption(StockOrderKey, StockLabel + " (no order or event)"));
        }

        return options;
    }

    private static IEnumerable<QueueRow> Narrow(IEnumerable<QueueRow> rows, QueueFilter filter)
    {
        string? search = string.IsNullOrWhiteSpace(filter.Search) ? null : filter.Search.Trim();
        return rows.Where(row =>
            (filter.WorkflowId is null || row.Batch.WorkflowId == filter.WorkflowId)
            && (filter.Stage is null || string.Equals(row.Line.StageName, filter.Stage, StringComparison.OrdinalIgnoreCase))
            && (filter.Order is null || string.Equals(row.OrderKey, filter.Order, StringComparison.Ordinal))
            && (search is null || Matches(row, search)));
    }

    private static bool MatchesQuick(QueueRow row, QueueQuickFilter quick) => quick switch
    {
        QueueQuickFilter.ReadyToAdvance => row.Readiness == QueueReadiness.Ready,
        QueueQuickFilter.Waiting => row.Readiness == QueueReadiness.Waiting,
        _ => true,
    };

    private static bool Matches(QueueRow row, string search)
    {
        string?[] fields = [row.ProductName, row.VariantName, row.Sku, row.Line.VariantLabel, row.Batch.WorkflowName, row.Line.StageName, row.Batch.SourceOrderLabel ?? row.Batch.Event?.Name ?? StockLabel];
        return fields.Any(field => field is not null && field.Contains(search, StringComparison.OrdinalIgnoreCase));
    }

    // Not-started work sorts first and work at a stage no longer in the workflow sorts last.
    private static int StageSortKey(QueueRow row) =>
        row.Line.StageId is null ? 0 : row.StageNumber > 0 ? row.StageNumber : int.MaxValue;

    private static QueueRow ToRow(BoardBatch batch, BoardLine line, IReadOnlyDictionary<Guid, ProductInfo> products, DateTimeOffset now)
    {
        int index = line.StageId is Guid stageId ? IndexOf(batch.Stages, stageId) : -1;
        string productName = line.VariantLabel;
        string? variantName = null;
        string? sku = null;
        IReadOnlyList<WoodComponentContract> wood = [];
        if (products.TryGetValue(line.VariantId, out ProductInfo? product))
        {
            productName = product.ProductName;
            variantName = product.VariantName;
            sku = product.Sku;
            wood = product.Wood;
        }

        return new QueueRow(
            line,
            batch,
            productName,
            variantName,
            sku,
            index + 1,
            batch.Stages.Count,
            line.StageId is not null && index < 0 && batch.Stages.Count > 0 ? QueueReadiness.Blocked : ReadinessOf(line, now),
            WaitDisplay.Describe(line.WaitUntilUtc, now),
            wood);
    }

    private static int IndexOf(IReadOnlyList<StageOption> stages, Guid stageId)
    {
        for (int index = 0; index < stages.Count; index++)
        {
            if (stages[index].StageId == stageId)
            {
                return index;
            }
        }

        return -1;
    }
}
