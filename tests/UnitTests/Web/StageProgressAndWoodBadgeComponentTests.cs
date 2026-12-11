using AngleSharp.Dom;
using Bunit;
using PenguinPlank.Web.Operations;
using PenguinPlank.Web.Pages.Operations;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Component tests for <see cref="StageProgressIndicator"/> and <see cref="WoodBadges"/> (requirements 1.1, 1.4, 2.1, 2.2, 2.8).</summary>
public sealed class StageProgressAndWoodBadgeComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Fact]
    public void StageProgressIndicator_MiddleStage_ShowsOneSegmentPerStageFilledUpToTheStageWithTextAndLabel()
    {
        IRenderedComponent<StageProgressIndicator> cut = RenderProgress(2, 4);

        IReadOnlyList<IElement> segments = cut.FindAll(".stage-progress-segment");
        Assert.Equal(4, segments.Count);
        Assert.Equal(2, cut.FindAll(".stage-progress-segment.is-filled").Count);
        Assert.Equal("stage 2 of 4", cut.Find(".stage-progress-text").TextContent);
        IElement bar = cut.Find(".stage-progress-segments");
        Assert.Equal("img", bar.GetAttribute("role"));
        Assert.Equal("Stage 2 of 4", bar.GetAttribute("aria-label"));
        Assert.Empty(cut.FindAll(".is-continuous"));
    }

    [Fact]
    public void StageProgressIndicator_StageZero_ShowsEmptySegmentsAndNoStageNumberText()
    {
        IRenderedComponent<StageProgressIndicator> cut = RenderProgress(0, 3);

        Assert.Equal(3, cut.FindAll(".stage-progress-segment").Count);
        Assert.Empty(cut.FindAll(".stage-progress-segment.is-filled"));
        Assert.Empty(cut.FindAll(".stage-progress-text"));
        Assert.DoesNotContain("stage 0", cut.Markup, StringComparison.Ordinal);
        Assert.Equal("Unknown stage", cut.Find(".stage-progress-segments").GetAttribute("aria-label"));
    }

    [Fact]
    public void StageProgressIndicator_ElevenStages_DrawsAContinuousBarInsteadOfSegments()
    {
        IRenderedComponent<StageProgressIndicator> cut = RenderProgress(5, 11);

        Assert.Single(cut.FindAll(".stage-progress.is-continuous"));
        Assert.Empty(cut.FindAll(".stage-progress-segment"));
        Assert.Contains("width: 45.45%", cut.Find(".stage-progress-fill").GetAttribute("style"), StringComparison.Ordinal);
        Assert.Equal("stage 5 of 11", cut.Find(".stage-progress-text").TextContent);
    }

    [Fact]
    public void WoodBadges_VisibleSpecies_ShowsNameAndTintClassForEach()
    {
        WoodBadgeSet set = Set(0, ("Cherry", WoodTintKey.Cherry), ("Walnut", WoodTintKey.Walnut), ("Maple", WoodTintKey.Maple), ("Ash", WoodTintKey.Neutral));

        IRenderedComponent<WoodBadges> cut = _context.Render<WoodBadges>(parameters => parameters.Add(component => component.Badges, set));

        IReadOnlyList<IElement> pills = cut.FindAll(".wood-badge");
        Assert.Equal(["Cherry", "Walnut", "Maple", "Ash"], pills.Select(pill => pill.TextContent));
        Assert.Contains("wood-cherry", pills[0].ClassList);
        Assert.Contains("wood-walnut", pills[1].ClassList);
        Assert.Contains("wood-maple", pills[2].ClassList);
        Assert.Contains("wood-neutral", pills[3].ClassList);
    }

    [Fact]
    public void WoodBadges_Overflow_ShowsAPlusPillWithAnAccessibleLabel()
    {
        WoodBadgeSet set = Set(2, ("Cherry", WoodTintKey.Cherry));

        IRenderedComponent<WoodBadges> cut = _context.Render<WoodBadges>(parameters => parameters.Add(component => component.Badges, set));

        IElement overflow = Assert.Single(cut.FindAll(".wood-badge[aria-label]"));
        Assert.Equal("+2", overflow.TextContent);
        Assert.Equal("and 2 more species", overflow.GetAttribute("aria-label"));
    }

    [Fact]
    public void WoodBadges_EmptySet_RendersNothing()
    {
        IRenderedComponent<WoodBadges> cut = _context.Render<WoodBadges>(parameters => parameters.Add(component => component.Badges, Set(0)));

        Assert.Empty(cut.Markup.Trim());
    }

    private IRenderedComponent<StageProgressIndicator> RenderProgress(int stageNumber, int stageCount) =>
        _context.Render<StageProgressIndicator>(parameters => parameters
            .Add(component => component.StageNumber, stageNumber)
            .Add(component => component.StageCount, stageCount));

    private static WoodBadgeSet Set(int overflow, params (string Name, WoodTintKey Tint)[] badges) =>
        new([.. badges.Select(badge => new WoodBadge(Guid.NewGuid(), badge.Name, badge.Tint))], overflow);
}
