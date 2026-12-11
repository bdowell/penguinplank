using AngleSharp.Dom;
using Bunit;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Costing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Result tiles and the Add to order gate on the Recipes page.</summary>
/// <remarks><b>Validates: Requirements 1.1, 1.2, 1.3, 1.4, 2.1, 2.2, 2.3, 2.4, 2.5.</b></remarks>
public sealed partial class LumberCostingComponentTests
{
    private const string AddToOrderReason = "Save your changes first. Orders use the saved recipe.";

    [Fact]
    public void ResultTiles_CompleteRecipe_ShowsBoardFeetAndCostAsLargeValues()
    {
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);

        IElement totals = page.Find("#recipe-totals");
        Assert.Equal("DIV", totals.TagName);
        IElement[] tiles = [.. totals.QuerySelectorAll(".card.card-body.dash-stat")];
        Assert.Equal(2, tiles.Length);
        Assert.Equal(
            ["Board feet per product, including waste", "Estimated lumber cost per product"],
            tiles.Select(tile => tile.QuerySelector(".dash-stat-label")!.TextContent.Trim()));
        IElement boardFeet = page.Find("#recipe-board-feet");
        Assert.Same(tiles[0], boardFeet.ParentElement);
        Assert.True(boardFeet.ClassList.Contains("dash-stat-value"));
        Assert.Equal("1.000 bf", boardFeet.TextContent.Trim());
        IElement cost = page.Find("#recipe-cost");
        Assert.Same(tiles[1], cost.ParentElement);
        Assert.True(cost.ClassList.Contains("dash-stat-value"));
        Assert.Equal("$10.00", cost.TextContent.Trim());
        Assert.Empty(page.FindAll("#recipe-cost-incomplete"));
        Assert.Empty(page.FindAll("dl#recipe-totals"));
        Assert.Equal(
            "Estimates use finished volume plus the waste allowance.",
            page.Find("#recipe-totals-note").TextContent.Trim());
    }

    [Fact]
    public void ResultTiles_BlankPrice_ShowsTheIncompleteBadgeInsideTheCostTile()
    {
        _costing.Reads.Enqueue(ApiResult.Success(SavedWith(_first, 12, 1, 12, null)));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);

        IElement badge = page.Find("#recipe-cost-incomplete");
        Assert.Same(page.Find("#recipe-cost").ParentElement, badge.ParentElement);
        Assert.Contains("Incomplete:", badge.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultTiles_UnknownTotals_ShowsTheExplanationInNormalText()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);

        IElement boardFeet = page.Find("#recipe-board-feet");
        Assert.Equal(
            "Enter every part's size and wood groups to see the total board feet.",
            boardFeet.TextContent.Trim());
        Assert.False(boardFeet.ClassList.Contains("dash-stat-value"));
        Assert.False(page.Find("#recipe-cost").ClassList.Contains("dash-stat-value"));
    }

    [Fact]
    public void AddToOrder_SavedThenEditedThenSaved_IsGatedOnUnsavedChanges()
    {
        _costing.Reads.Enqueue(Saved(_first));
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);

        IElement button = page.Find("#recipe-add-to-order");
        Assert.False(button.HasAttribute("disabled"));
        Assert.False(button.HasAttribute("aria-describedby"));
        Assert.Empty(page.FindAll("#recipe-add-to-order-reason"));

        page.Find("#part-0-length").Change("13");

        button = page.Find("#recipe-add-to-order");
        Assert.True(button.HasAttribute("disabled"));
        Assert.Equal("recipe-add-to-order-reason", button.GetAttribute("aria-describedby"));
        Assert.Equal(AddToOrderReason, page.Find("#recipe-add-to-order-reason").TextContent.Trim());

        page.Find("#recipe-save").Click();

        button = page.Find("#recipe-add-to-order");
        Assert.False(button.HasAttribute("disabled"));
        Assert.False(button.HasAttribute("aria-describedby"));
        Assert.Empty(page.FindAll("#recipe-add-to-order-reason"));
    }

    [Fact]
    public void Render_SavedRecipe_HasNoSeparateNoteAboutSavingBeforeAddingToTheOrder()
    {
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);

        Assert.DoesNotContain("Adding to the order uses the saved recipe", page.Markup, StringComparison.Ordinal);
    }
}
