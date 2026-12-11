using AngleSharp.Dom;
using Bunit;
using PenguinPlank.Web.Layout;

namespace PenguinPlank.UnitTests.Web;

public sealed class ClockIconComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Render_WithLabel_IsAnInlineSvgNamedByTheLabel()
    {
        IRenderedComponent<ClockIcon> icon = _context.Render<ClockIcon>(parameters => parameters
            .Add(component => component.Label, "Waiting 2 days"));

        IElement svg = icon.Find("svg");
        Assert.Equal("img", svg.GetAttribute("role"));
        Assert.Equal("Waiting 2 days", svg.GetAttribute("aria-label"));
        Assert.Null(svg.GetAttribute("aria-hidden"));
        Assert.Equal("currentColor", svg.GetAttribute("fill"));
    }

    [Fact]
    public void Render_WithoutLabel_IsHiddenFromAssistiveTechnologyAtTheDefaultSize()
    {
        IRenderedComponent<ClockIcon> icon = _context.Render<ClockIcon>();

        IElement svg = icon.Find("svg");
        Assert.Equal("true", svg.GetAttribute("aria-hidden"));
        Assert.Null(svg.GetAttribute("role"));
        Assert.Null(svg.GetAttribute("aria-label"));
        Assert.Equal("14", svg.GetAttribute("width"));
        Assert.Equal("14", svg.GetAttribute("height"));
    }

    [Fact]
    public void Render_WithSize_SetsWidthAndHeight()
    {
        IRenderedComponent<ClockIcon> icon = _context.Render<ClockIcon>(parameters => parameters
            .Add(component => component.Size, 20));

        IElement svg = icon.Find("svg");
        Assert.Equal("20", svg.GetAttribute("width"));
        Assert.Equal("20", svg.GetAttribute("height"));
    }
}
