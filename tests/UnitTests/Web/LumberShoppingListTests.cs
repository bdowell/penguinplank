using System.Globalization;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Web.Fulfillment;

namespace PenguinPlank.UnitTests.Web;

/// <summary>On-hand, Buy overrides, prices and partial totals of the lumber shopping list, and its copied text.</summary>
public sealed class LumberShoppingListTests
{
    private static LumberPlanRowContract Row(string wood, decimal boardFeet, decimal? price) =>
        new() { Wood = wood, BoardFeet = boardFeet, PricePerBoardFoot = price, PriceSource = price is null ? "Missing" : "WoodType" };

    [Fact]
    public void Build_OnHandUnknown_LeavesBuyAndCostUnknownAndTheTotalPartial()
    {
        ShoppingList list = LumberShoppingListBuilder.Build([Row("Cherry (4/4)", 10m, 7m)], new LumberInputs(), ShoppingListGaps.None);

        ShoppingListLine line = Assert.Single(list.Lines);
        Assert.Null(line.OnHand);
        Assert.Null(line.Buy);
        Assert.Null(line.Cost);
        Assert.True(list.IsPartial);
        Assert.Equal(1, list.UnknownOnHand);
        Assert.Equal("Unknown", list.TotalText(CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(4, 6, 42)]
    [InlineData(10, 0, 0)]
    [InlineData(12, 0, 0)]
    public void Build_OnHand_BuysTheRequirementMinusOnHandFlooredAtZero(decimal onHand, decimal buy, decimal cost)
    {
        var inputs = new LumberInputs();
        inputs.OnHand["cherry (4/4)"] = onHand;

        ShoppingList list = LumberShoppingListBuilder.Build([Row("Cherry (4/4)", 10m, 7m)], inputs, ShoppingListGaps.None);

        Assert.Equal(buy, list.Lines[0].Buy);
        Assert.Equal(cost, list.Total);
        Assert.False(list.IsPartial);
    }

    [Fact]
    public void Build_BuyOverride_WinsOverTheSuggestionAndRecalculatesTheCost()
    {
        var inputs = new LumberInputs();
        inputs.OnHand["Walnut (4/4 FAS)"] = 1m;
        inputs.BuyOverride["Walnut (4/4 FAS)"] = 8m;

        ShoppingListLine line = Assert.Single(LumberShoppingListBuilder.Build([Row("Walnut (4/4 FAS)", 5.25m, 11.16m)], inputs, ShoppingListGaps.None).Lines);

        Assert.Equal(4.25m, line.DefaultBuy);
        Assert.Equal(8m, line.Buy);
        Assert.Equal(89.28m, line.Cost);
    }

    [Fact]
    public void Build_OverrideWithUnknownOnHand_HasAKnownCost()
    {
        var inputs = new LumberInputs();
        inputs.BuyOverride["Hickory (4/4)"] = 3m;

        ShoppingList list = LumberShoppingListBuilder.Build([Row("Hickory (4/4)", 2m, 5.43m)], inputs, ShoppingListGaps.None);

        Assert.Equal(16.29m, list.Total);
        Assert.Equal(0, list.UnknownOnHand);
        Assert.False(list.IsPartial);
    }

    [Fact]
    public void Build_MissingPrice_KeepsTheRowWithAnUnknownCostAndMarksThePartialTotal()
    {
        var inputs = new LumberInputs();
        inputs.OnHand["Maple"] = 0m;
        inputs.OnHand["Cherry"] = 0m;

        ShoppingList list = LumberShoppingListBuilder.Build([Row("Maple", 2m, null), Row("Cherry", 1m, 7m)], inputs, ShoppingListGaps.None);

        Assert.Null(list.Lines[0].Cost);
        Assert.Equal(7m, list.Total);
        Assert.Equal(1, list.MissingPrices);
        Assert.True(list.IsPartial);
    }

    [Fact]
    public void Build_MissingRecipeOrExcludedUnits_MarksThePartialTotal()
    {
        var inputs = new LumberInputs();
        inputs.OnHand["Cherry"] = 0m;

        ShoppingList list = LumberShoppingListBuilder.Build([Row("Cherry", 1m, 7m)], inputs, new ShoppingListGaps(["Tray"], [], 2, 0));

        Assert.True(list.IsPartial);
        string[] notes = [.. ShoppingListText.Describe(list, CultureInfo.InvariantCulture)];
        Assert.Contains(notes, note => note.Contains("Tray", StringComparison.Ordinal));
        Assert.Contains(notes, note => note.Contains("catalog match", StringComparison.Ordinal));
    }

    [Fact]
    public void AssumeZeroOnHand_SetsOnlyTheUnknownAmounts()
    {
        var inputs = new LumberInputs();
        inputs.OnHand["Cherry"] = 3m;
        ShoppingList list = LumberShoppingListBuilder.Build([Row("Cherry", 5m, 7m), Row("Walnut", 2m, 11m)], inputs, ShoppingListGaps.None);

        LumberShoppingListBuilder.AssumeZeroOnHand(list, inputs);

        Assert.Equal(3m, inputs.OnHand["Cherry"]);
        Assert.Equal(0m, inputs.OnHand["Walnut"]);
    }

    [Fact]
    public void Cost_RoundsEachLineToTheCentAndTheTotalAddsTheRoundedLines()
    {
        var inputs = new LumberInputs();
        inputs.OnHand["A"] = 0m;
        inputs.OnHand["B"] = 0m;

        ShoppingList list = LumberShoppingListBuilder.Build([Row("A", 1.005m, 1m), Row("B", 1.005m, 1m)], inputs, ShoppingListGaps.None);

        Assert.Equal(1.01m, list.Lines[0].Cost);
        Assert.Equal(2.02m, list.Total);
    }

    [Fact]
    public void Format_ListsScopeWoodBuyCostAndTotalForTheLumberyard()
    {
        var inputs = new LumberInputs();
        inputs.OnHand["Cherry (4/4)"] = 2m;
        ShoppingList list = LumberShoppingListBuilder.Build([Row("Cherry (4/4)", 10m, 6.99m), Row("Maple", 1m, null)], inputs, ShoppingListGaps.None);

        string text = ShoppingListText.Format("All open orders (3)", list, CultureInfo.InvariantCulture);

        Assert.StartsWith("Lumber shopping list: All open orders (3)", text, StringComparison.Ordinal);
        Assert.Contains("- Cherry (4/4): buy 8.0 bd ft @ $6.99/bd ft = $55.92", text, StringComparison.Ordinal);
        Assert.Contains("- Maple: buy ? bd ft (on hand unknown) = price unknown", text, StringComparison.Ordinal);
        Assert.Contains("Estimated total: $55.92 (partial)", text, StringComparison.Ordinal);
    }
}
