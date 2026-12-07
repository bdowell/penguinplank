using PenguinPlank.Application.Costing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Domain.Wholesale;

namespace PenguinPlank.UnitTests.Costing;

/// <summary>
/// The shopping-list requirements: board feet per wood type (species, thickness and grade) including waste, the wood type
/// price with the recipe price as a fallback, and missing recipes or prices reported instead of failing.
/// </summary>
public sealed class LumberPlanTests
{
    private static readonly Guid s_cherryBoard = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
    private static readonly Guid s_walnutBoard = Guid.Parse("00000000-0000-0000-0000-0000000000c2");
    private static readonly Guid s_noRecipe = Guid.Parse("00000000-0000-0000-0000-0000000000c3");

    // 12 x 8 x 1 inch, one strip group: 96 cubic inches = 2/3 board foot, plus 50% waste = 1 board foot each.
    private static LumberPlanItem Item(int quantity, string wood, decimal? recipePrice = null) =>
        new(quantity, [new LumberPlanPart(12m, 1m, 1, 50m, [new LumberPlanStrip(wood, 2, 4m, recipePrice)])]);

    [Fact]
    public void Calculate_SameWoodAcrossProducts_SumsOneRowWithTheWoodTypePrice()
    {
        IReadOnlyList<LumberPlanRow> rows = LumberPlanCalculator.Calculate(
            [Item(3, "Cherry (4/4)", 5m), Item(2, "cherry (4/4)")],
            new Dictionary<string, decimal?> { ["Cherry (4/4)"] = 6.99m });

        LumberPlanRow row = Assert.Single(rows);
        Assert.Equal("Cherry (4/4)", row.Wood);
        Assert.Equal(5m, row.BoardFeet);
        Assert.Equal((6.99m, LumberPriceSource.WoodType), (row.PricePerBoardFoot, row.PriceSource));
    }

    [Fact]
    public void Calculate_DifferentThicknessOrGrade_KeepsSeparateRows()
    {
        IReadOnlyList<LumberPlanRow> rows = LumberPlanCalculator.Calculate(
            [Item(1, "Walnut (4/4 FAS)"), Item(1, "Walnut (4/4 Premium)"), Item(1, "Walnut (8/4 FAS)")],
            new Dictionary<string, decimal?>());

        Assert.Equal(["Walnut (4/4 FAS)", "Walnut (4/4 Premium)", "Walnut (8/4 FAS)"], rows.Select(row => row.Wood));
    }

    [Fact]
    public void Calculate_NoWoodTypePrice_UsesTheHighestRecipePriceOrMarksItMissing()
    {
        IReadOnlyList<LumberPlanRow> rows = LumberPlanCalculator.Calculate(
            [Item(1, "Hickory", 5m), Item(1, "Hickory", 6m), Item(1, "Maple")],
            new Dictionary<string, decimal?> { ["Maple"] = null });

        Assert.Equal((6m, LumberPriceSource.Recipe), (rows[0].PricePerBoardFoot, rows[0].PriceSource));
        Assert.Equal((null, LumberPriceSource.Missing), ((decimal?)rows[1].PricePerBoardFoot, rows[1].PriceSource));
    }

    [Fact]
    public async Task PlanAsync_MissingRecipe_IsReportedAndTheRestIsStillCalculatedAsync()
    {
        var service = new LumberPlanService(new Recipes(), new Prices());

        Result<LumberPlanResult> result = await service.PlanAsync(
            [new OrderItemRequest(s_cherryBoard, 2), new OrderItemRequest(s_noRecipe, 1), new OrderItemRequest(s_cherryBoard, 1)],
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal([s_noRecipe], result.Value.MissingRecipeVariantIds);
        LumberPlanRow row = Assert.Single(result.Value.Rows);
        Assert.Equal(3m, row.BoardFeet);
        Assert.Equal(6.99m, row.PricePerBoardFoot);
    }

    [Fact]
    public async Task PlanAsync_InvalidRecipe_IsReportedAsInvalidAsync()
    {
        var service = new LumberPlanService(new Recipes(), new Prices());

        Result<LumberPlanResult> result = await service.PlanAsync([new OrderItemRequest(s_walnutBoard, 1)], CancellationToken.None);

        Assert.Equal([s_walnutBoard], result.Value.InvalidRecipeVariantIds);
        Assert.Empty(result.Value.Rows);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task PlanAsync_NonPositiveQuantity_IsRejectedAsync(int quantity)
    {
        Result<LumberPlanResult> result = await new LumberPlanService(new Recipes(), new Prices())
            .PlanAsync([new OrderItemRequest(s_cherryBoard, quantity)], CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData(" #1042 ", "#1042")]
    public void Normalize_Reference_TrimsAndBlankUnlinks(string? input, string? expected)
    {
        Result<string?> result = ShopifyOrderReferencePolicy.Normalize(input);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void Normalize_TooLongReference_IsRejected()
    {
        Assert.Equal(ErrorCode.Validation, ShopifyOrderReferencePolicy.Normalize(new string('1', ShopifyOrderReferencePolicy.MaximumLength + 1)).Error.Code);
    }

    private sealed class Prices : IWoodPriceReader
    {
        public Task<IReadOnlyDictionary<string, decimal?>> GetPricesAsync(IReadOnlyCollection<string> woodNames, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, decimal?>>(new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase) { ["Cherry (4/4)"] = 6.99m });
    }

    private sealed class Recipes : ILumberRecipeStore
    {
        public Task<RecipeSnapshot?> GetAsync(Guid variantId, CancellationToken cancellationToken)
        {
            RecipeSnapshot? snapshot = variantId == s_cherryBoard
                ? new RecipeSnapshot(new RecipeDraft(variantId, [Part(8m, 2, 4m)]), "v")
                : variantId == s_walnutBoard
                    ? new RecipeSnapshot(new RecipeDraft(variantId, [Part(8m, 1, 4m)]), "v")
                    : null;
            return Task.FromResult(snapshot);
        }

        public Task<IReadOnlyList<Guid>> FindVariantsWithRecipesAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result> CreateAsync(RecipeDraft draft, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> UpdateAsync(RecipeDraft draft, byte[] expectedVersion, CancellationToken cancellationToken) => throw new NotSupportedException();

        // A strip total that does not match the width is invalid, which is how the walnut recipe fails.
        private static RecipePartDraft Part(decimal width, int strips, decimal stripWidth) =>
            new("Top", 1, LumberGrain.Edge, 12m, width, 1m, 50m, [new RecipeStripDraft(width == strips * stripWidth ? "Cherry (4/4)" : "Walnut (4/4 FAS)", strips, stripWidth, 5m)]);
    }
}
