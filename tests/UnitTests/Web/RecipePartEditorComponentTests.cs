using AngleSharp.Dom;
using Bunit;
using PenguinPlank.Web.Costing;
using PenguinPlank.Web.Pages.Costing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Behavior of one recipe part's header (summary, board feet badge and share) and its number input sizing.</summary>
public sealed class RecipePartEditorComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Render_PartAndTotalKnown_ShowsBoardFeetBadgeWithShare()
    {
        IRenderedComponent<RecipePartEditor> editor = RenderEditor(KnownPart(), totalBoardFeet: 1.633m);

        IElement badge = editor.Find("#part-0-board-feet");

        Assert.Equal("0.934 bf \u00B7 57%", badge.TextContent.Trim());
        Assert.Equal("badge text-bg-light border", badge.GetAttribute("class"));
    }

    [Fact]
    public void Render_TotalUnknown_ShowsBoardFeetWithoutShare()
    {
        IRenderedComponent<RecipePartEditor> editor = RenderEditor(KnownPart(), totalBoardFeet: null);

        Assert.Equal("0.934 bf", editor.Find("#part-0-board-feet").TextContent.Trim());
    }

    [Fact]
    public void Render_PartBoardFeetUnknown_ShowsPlaceholderWithoutShare()
    {
        PartEdit part = KnownPart();
        part.ThicknessInches = null;

        IRenderedComponent<RecipePartEditor> editor = RenderEditor(part, totalBoardFeet: 1.633m);

        Assert.Equal("bf \u2014", editor.Find("#part-0-board-feet").TextContent.Trim());
    }

    [Fact]
    public void Render_Header_SummaryFollowsNameWithoutAutoMargin()
    {
        IRenderedComponent<RecipePartEditor> editor = RenderEditor(KnownPart(), totalBoardFeet: 1.633m);

        IElement summary = editor.Find("#part-0-summary");

        Assert.DoesNotContain("ms-md-auto", summary.ClassList);
        Assert.Contains("flex-wrap", editor.Find("#part-0-toggle").ClassList);
        Assert.NotNull(summary.QuerySelector("#part-0-board-feet"));
    }

    [Theory]
    [InlineData("#part-0-quantity")]
    [InlineData("#part-0-waste")]
    [InlineData("#part-0-length")]
    [InlineData("#part-0-width")]
    [InlineData("#part-0-thickness")]
    [InlineData("#part-0-strip-0-count")]
    [InlineData("#part-0-strip-0-width")]
    [InlineData("#part-0-strip-0-price")]
    public void Render_NumberInput_HasRecipeNumberClass(string selector)
    {
        IRenderedComponent<RecipePartEditor> editor = RenderEditor(KnownPart(), totalBoardFeet: 1.633m);

        IElement input = editor.Find(selector);

        Assert.Equal("number", input.GetAttribute("type"));
        Assert.Contains("recipe-number", input.ClassList);
    }

    [Fact]
    public void Render_TextInputAndSelects_DoNotHaveRecipeNumberClass()
    {
        IRenderedComponent<RecipePartEditor> editor = RenderEditor(KnownPart(), totalBoardFeet: 1.633m);

        Assert.DoesNotContain("recipe-number", editor.Find("#part-0-name").ClassList);
        Assert.DoesNotContain("recipe-number", editor.Find("#part-0-grain").ClassList);
        Assert.DoesNotContain("recipe-number", editor.Find("#part-0-strip-0-wood").ClassList);
    }

    /// <summary>A part of 12 x 12 x 0.934 in with no waste, which is exactly 0.934 board feet.</summary>
    private static PartEdit KnownPart() => new()
    {
        IsOpen = true,
        Name = "Main",
        Quantity = 1,
        LengthInches = 12m,
        WidthInches = 12m,
        ThicknessInches = 0.934m,
        WastePercent = 0m,
        Strips = [new StripEdit { Wood = "Maple", Count = 1, WidthInches = 12m, PricePerBoardFoot = 10m }],
    };

    private IRenderedComponent<RecipePartEditor> RenderEditor(PartEdit part, decimal? totalBoardFeet) =>
        _context.Render<RecipePartEditor>(parameters => parameters
            .Add(component => component.Part, part)
            .Add(component => component.Index, 0)
            .Add(component => component.TotalBoardFeet, totalBoardFeet));
}
