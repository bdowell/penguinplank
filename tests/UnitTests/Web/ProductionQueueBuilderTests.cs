using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class ProductionQueueBuilderTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_cut = Guid.NewGuid();
    private static readonly Guid s_sand = Guid.NewGuid();
    private static readonly Guid s_oil = Guid.NewGuid();
    private static readonly IReadOnlyList<StageOption> s_stages = [new(s_cut, "Cut"), new(s_sand, "Sand"), new(s_oil, "Oil")];

    [Fact]
    public void Build_Rows_SortByNearestTargetDateWithUndatedWorkLast()
    {
        WorkshopBoardView view = Board(
            Batch("Late", target: null, Line("Undated", 1, s_cut)),
            Batch("Soon", target: new DateOnly(2026, 12, 10), Line("Board", 1, s_cut)),
            Batch("Sooner", target: new DateOnly(2026, 12, 8), Line("Tray", 1, s_cut)));

        IReadOnlyList<QueueRow> rows = ProductionQueueBuilder.Build(view, new Dictionary<Guid, ProductInfo>(), s_now);

        Assert.Equal(["Tray", "Board", "Undated"], rows.Select(row => row.ProductName));
    }

    [Fact]
    public void Build_ProductInfo_SplitsProductVariantAndSkuAndKeepsTheBatch()
    {
        BoardLine line = Line("SKU-1 Walnut", 3, s_sand);
        BoardBatch batch = Batch("Order", target: null, line) with { SourceOrderLabel = "Faire order FA-1" };

        QueueRow row = Assert.Single(ProductionQueueBuilder.Build(Board(batch), new Dictionary<Guid, ProductInfo> { [line.VariantId] = new("Bread Board", "Walnut 12 in", "SKU-1") }, s_now));

        Assert.Equal(("Bread Board", "Walnut 12 in", "SKU-1"), (row.ProductName, row.VariantName, row.Sku));
        Assert.Equal((2, 3), (row.StageNumber, row.StageCount));
        Assert.Equal(batch.BatchId, row.Batch.BatchId);
        Assert.Equal("Faire order FA-1", row.OrderKey);
    }

    [Fact]
    public void Build_VariantWood_IsCarriedOntoTheRowAndIsEmptyWhenUnknown()
    {
        BoardLine known = Line("SKU-1 Walnut", 3, s_sand);
        BoardLine unknown = Line("SKU-2 Plain", 1, s_sand);
        var component = new WoodComponentContract { WoodSpeciesId = Guid.NewGuid(), Proportion = 100m };
        var products = new Dictionary<Guid, ProductInfo> { [known.VariantId] = new("Bread Board", "Walnut", "SKU-1", [component]) };

        IReadOnlyList<QueueRow> rows = ProductionQueueBuilder.Build(Board(Batch("A", null, known, unknown)), products, s_now);

        Assert.Same(component, Assert.Single(rows.Single(row => row.Line.LineId == known.LineId).Wood));
        Assert.Empty(rows.Single(row => row.Line.LineId == unknown.LineId).Wood);
    }

    [Theory]
    [InlineData(60, true, QueueReadiness.Waiting)]
    [InlineData(-1, true, QueueReadiness.Ready)]
    [InlineData(null, true, QueueReadiness.Ready)]
    [InlineData(null, false, QueueReadiness.AtLastStage)]
    [InlineData(30, false, QueueReadiness.Waiting)]
    public void ReadinessOf_WaitAndNextStage_FollowTheStageRules(int? waitMinutes, bool hasNext, QueueReadiness expected)
    {
        BoardLine line = Line("Board", 1, s_cut, waitUntil: waitMinutes is int minutes ? s_now.AddMinutes(minutes) : null) with
        {
            NextStageId = hasNext ? s_sand : null,
            NextStageName = hasNext ? "Sand" : null,
        };

        Assert.Equal(expected, ProductionQueueBuilder.ReadinessOf(line, s_now));
    }

    [Fact]
    public void QuickUnits_CountUnitsNotLinesAfterTheOtherFilters()
    {
        WorkshopBoardView view = Board(
            Batch("A", null, Line("Board", 4, s_cut), Line("Board", 2, s_cut, waitUntil: s_now.AddHours(1))),
            Batch("B", null, Line("Tray", 5, s_sand)));
        IReadOnlyList<QueueRow> rows = ProductionQueueBuilder.Build(view, new Dictionary<Guid, ProductInfo>(), s_now);

        IReadOnlyDictionary<QueueQuickFilter, int> all = ProductionQueueBuilder.QuickUnits(rows, new QueueFilter());
        IReadOnlyDictionary<QueueQuickFilter, int> trays = ProductionQueueBuilder.QuickUnits(rows, new QueueFilter(Search: "tray"));

        Assert.Equal((11, 9, 2), (all[QueueQuickFilter.All], all[QueueQuickFilter.ReadyToAdvance], all[QueueQuickFilter.Waiting]));
        Assert.Equal((5, 5, 0), (trays[QueueQuickFilter.All], trays[QueueQuickFilter.ReadyToAdvance], trays[QueueQuickFilter.Waiting]));
    }

    [Fact]
    public void Apply_StageAndStockOrderFilters_MatchOnlyThoseRows()
    {
        BoardBatch forOrder = Batch("A", null, Line("Board", 1, s_cut)) with { SourceOrderLabel = "Faire order FA-1" };
        BoardBatch forStock = Batch("B", null, Line("Tray", 1, s_sand));
        IReadOnlyList<QueueRow> rows = ProductionQueueBuilder.Build(Board(forOrder, forStock), new Dictionary<Guid, ProductInfo>(), s_now);

        Assert.Equal("Tray", Assert.Single(ProductionQueueBuilder.Apply(rows, new QueueFilter(Order: ProductionQueueBuilder.StockOrderKey))).ProductName);
        Assert.Equal("Board", Assert.Single(ProductionQueueBuilder.Apply(rows, new QueueFilter(Stage: "cut"))).ProductName);
        Assert.Equal(["Faire order FA-1", ProductionQueueBuilder.StockOrderKey], ProductionQueueBuilder.OrderOptions(rows).Select(option => option.Value));
    }

    [Fact]
    public void Group_OccupiedStagesInWorkflowSequenceWithUnitTotals()
    {
        WorkshopBoardView view = Board(
            Batch("A", null, Line("Board", 2, s_oil), Line("Board", 3, s_cut)),
            Batch("B", null, Line("Tray", 1, s_cut)));
        IReadOnlyList<QueueRow> rows = ProductionQueueBuilder.Build(view, new Dictionary<Guid, ProductInfo>(), s_now);

        IReadOnlyList<QueueGroup> groups = ProductionQueueBuilder.Group(rows);

        Assert.Equal([("Cut", 4), ("Oil", 2)], groups.Select(group => (group.StageName, group.Units)));
        Assert.Equal(rows.Sum(row => row.Line.Quantity), groups.Sum(group => group.Units));
    }

    private static WorkshopBoardView Board(params BoardBatch[] batches) => new([], batches);

    private static BoardBatch Batch(string name, DateOnly? target, params BoardLine[] lines)
    {
        Guid batchId = Guid.NewGuid();
        BoardLine[] owned = [.. lines.Select(line => line with { BatchId = batchId, TargetDate = target })];
        return new BoardBatch(batchId, Guid.Empty, "Boards", "Planned", 0, target, owned.Sum(line => line.Quantity), 0, false, false, owned, s_stages);
    }

    private static BoardLine Line(string label, int quantity, Guid stageId, DateTimeOffset? waitUntil = null)
    {
        int index = s_stages.ToList().FindIndex(stage => stage.StageId == stageId);
        StageOption? next = index + 1 < s_stages.Count ? s_stages[index + 1] : null;
        return new BoardLine(Guid.Empty, Guid.NewGuid(), label, quantity, stageId, s_stages[index].Name, next?.StageId, next?.Name, waitUntil, "e", 0, null, false, false, false, Guid.NewGuid());
    }
}
