using Bunit;
using Microsoft.AspNetCore.Components.Web;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Costing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Behavior of the cleaned-up Recipes screen: picker, status, totals, collapsible parts and live width checks.</summary>
public sealed partial class LumberCostingComponentTests
{
    private static LumberRecipeResponse SavedWith(Guid variant, decimal partWidth, int count, decimal stripWidth, decimal? price) => new()
    {
        VariantId = variant,
        ETag = "\"version\"",
        Recipe = new LumberRecipeContract
        {
            Parts =
            [
                new()
                {
                    Name = "Main",
                    Quantity = 1,
                    Grain = "Edge",
                    LengthInches = 12,
                    WidthInches = partWidth,
                    ThicknessInches = 1,
                    Strips = [new() { Wood = "Maple", Count = count, WidthInches = stripWidth, PricePerBoardFoot = price }],
                },
            ],
        },
    };

    private static void PressKey(IRenderedComponent<LumberCosting> page, string key) =>
        page.Find("#costing-variant-picker").KeyDown(new KeyboardEventArgs { Key = key });

    [Fact]
    public void Picker_ArrowDownThenEnter_OpensTheHighlightedVariant()
    {
        _costing.Reads.Enqueue(Saved(_second));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        page.Find("#costing-variant-picker").Focus();
        PressKey(page, "ArrowDown");
        PressKey(page, "ArrowDown");
        PressKey(page, "Enter");

        Assert.Contains("SECOND", page.Find("#recipe-heading").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#costing-variant-picker-listbox"));
    }

    [Fact]
    public void Picker_Escape_ClosesTheListWithoutChoosing()
    {
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        page.Find("#costing-variant-picker").Focus();
        Assert.NotEmpty(page.FindAll("#costing-variant-picker-listbox"));
        PressKey(page, "Escape");

        Assert.Empty(page.FindAll("#costing-variant-picker-listbox"));
        Assert.Empty(page.FindAll("#recipe-heading"));
    }

    [Fact]
    public void Status_LoadedRecipe_ShowsSavedThenUnsavedAfterAnEdit()
    {
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        Assert.Equal("Saved", page.Find("#recipe-status").TextContent.Trim());

        page.Find("#part-0-length").Change("13");
        Assert.Equal("Unsaved changes", page.Find("#recipe-status").TextContent.Trim());
    }

    [Fact]
    public void Switch_WithUnsavedChanges_AsksFirstAndKeepEditingPreservesTheEdits()
    {
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.Find("#part-0-length").Change("13");

        Open(page, _second);
        Assert.NotEmpty(page.FindAll("#switch-confirm"));
        Button(page, "Keep editing").Click();

        Assert.Empty(page.FindAll("#switch-confirm"));
        Assert.Equal("13", page.Find("#part-0-length").GetAttribute("value"));
        Assert.Contains("FIRST", page.Find("#recipe-heading").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Switch_WithNoChanges_OpensTheOtherVariantWithoutAsking()
    {
        _costing.Reads.Enqueue(Saved(_first));
        _costing.Reads.Enqueue(Saved(_second));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        Open(page, _second);

        Assert.Empty(page.FindAll("#switch-confirm"));
        Assert.Contains("SECOND", page.Find("#recipe-heading").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Totals_BlankPrice_IsLabeledIncompleteButZeroPriceIsNot()
    {
        _costing.Reads.Enqueue(ApiResult.Success(SavedWith(_first, 12, 1, 12, null)));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        Assert.NotEmpty(page.FindAll("#recipe-cost-incomplete"));

        page.Find("#part-0-strip-0-price").Change("0");
        Assert.Empty(page.FindAll("#recipe-cost-incomplete"));
    }

    [Fact]
    public void Part_CollapseAndReopen_KeepsTheEditedValues()
    {
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.Find("#part-0-length").Change("14");

        page.Find("#part-0-toggle").Click();
        Assert.True(page.Find("#part-0-panel").HasAttribute("hidden"));
        page.Find("#part-0-toggle").Click();

        Assert.False(page.Find("#part-0-panel").HasAttribute("hidden"));
        Assert.Equal("14", page.Find("#part-0-length").GetAttribute("value"));
    }

    [Fact]
    public void Part_AddedPart_OpensAndTheFirstPartStaysOpen()
    {
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        Button(page, "Add part").Click();

        Assert.False(page.Find("#part-0-panel").HasAttribute("hidden"));
        Assert.False(page.Find("#part-1-panel").HasAttribute("hidden"));
    }

    [Fact]
    public void Save_InvalidCollapsedPart_ExpandsItShowsTheProblemAndSendsNothing()
    {
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.Find("#part-0-length").Change(string.Empty);
        page.Find("#part-0-toggle").Click();
        Assert.True(page.Find("#part-0-panel").HasAttribute("hidden"));

        page.Find("#recipe-save").Click();

        Assert.False(page.Find("#part-0-panel").HasAttribute("hidden"));
        Assert.NotEmpty(page.FindAll("#part-0-problems"));
        Assert.Empty(_costing.Updated);
        Assert.Empty(_costing.Created);
    }

    [Fact]
    public void WidthCheck_MatchingStrips_ShowsTheSumAgainstTheTarget()
    {
        _costing.Reads.Enqueue(ApiResult.Success(SavedWith(_first, 9.75m, 13, 0.75m, 10)));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);

        string text = page.Find("#part-0-width-check").TextContent;
        Assert.Contains("9.75", text, StringComparison.Ordinal);
        Assert.DoesNotContain("short", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WidthCheck_CountReduced_ShowsHowFarShortLive()
    {
        _costing.Reads.Enqueue(ApiResult.Success(SavedWith(_first, 9.75m, 13, 0.75m, 10)));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);

        page.Find("#part-0-strip-0-count").Change("12");

        string text = page.Find("#part-0-width-check").TextContent;
        Assert.Contains("9.00", text, StringComparison.Ordinal);
        Assert.Contains("0.75", text, StringComparison.Ordinal);
        Assert.Contains("short", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("9.00", page.Find("#part-0-strip-0-total").TextContent.Trim());
    }

    [Fact]
    public void Save_ExistingSinglePartRecipe_UpdatesItAndReturnsToSaved()
    {
        _costing.Reads.Enqueue(Saved(_first));
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.Find("#part-0-length").Change("13");

        page.Find("#recipe-save").Click();

        Assert.Equal(13m, Assert.Single(_costing.Updated).Parts[0].LengthInches);
        Assert.Empty(_costing.Created);
        Assert.Equal("Saved", page.Find("#recipe-status").TextContent.Trim());
    }

    [Fact]
    public void Save_ExistingMultipartRecipe_SendsBothParts()
    {
        LumberRecipeResponse two = new()
        {
            VariantId = _first,
            ETag = "\"version\"",
            Recipe = new LumberRecipeContract { Parts = [PartContract("Base", "Edge", 1), PartContract("Top", "End", 2)] },
        };
        _costing.Reads.Enqueue(ApiResult.Success(two));
        _costing.Reads.Enqueue(ApiResult.Success(two));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.Find("#part-1-length").Change("20");

        page.Find("#recipe-save").Click();

        LumberRecipeContract sent = Assert.Single(_costing.Updated);
        Assert.Equal(["Base", "Top"], sent.Parts.Select(part => part.Name).ToArray());
        Assert.Equal(20m, sent.Parts[1].LengthInches);
    }
}
