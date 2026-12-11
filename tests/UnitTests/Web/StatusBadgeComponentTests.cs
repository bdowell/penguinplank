using AngleSharp.Dom;
using Bunit;
using PenguinPlank.Web.Emphasis;
using PenguinPlank.Web.Layout;

namespace PenguinPlank.UnitTests.Web;

public sealed class StatusBadgeComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Render_TextAndTone_ShowsTextWithToneClasses()
    {
        IRenderedComponent<StatusBadge> badge = _context.Render<StatusBadge>(parameters => parameters
            .Add(component => component.Text, "Missing 3")
            .Add(component => component.Tone, Tone.Danger));

        IElement span = badge.Find("span");
        Assert.Equal("Missing 3", span.TextContent);
        Assert.Equal("badge text-bg-danger", span.GetAttribute("class"));
        Assert.Null(span.GetAttribute("id"));
        Assert.Null(span.GetAttribute("aria-label"));
    }

    [Fact]
    public void Render_NoTone_UsesNeutralClasses()
    {
        IRenderedComponent<StatusBadge> badge = _context.Render<StatusBadge>(parameters => parameters
            .Add(component => component.Text, "Draft"));

        Assert.Equal("badge text-bg-light border", badge.Find("span").GetAttribute("class"));
    }

    [Fact]
    public void Render_IdAndLabel_SetsIdAndAriaLabel()
    {
        IRenderedComponent<StatusBadge> badge = _context.Render<StatusBadge>(parameters => parameters
            .Add(component => component.Text, "+2")
            .Add(component => component.Id, "variance-7")
            .Add(component => component.Label, "Surplus of 2"));

        IElement span = badge.Find("span");
        Assert.Equal("variance-7", span.GetAttribute("id"));
        Assert.Equal("Surplus of 2", span.GetAttribute("aria-label"));
    }

    [Fact]
    public void Render_Model_OverridesTextAndTone()
    {
        IRenderedComponent<StatusBadge> badge = _context.Render<StatusBadge>(parameters => parameters
            .Add(component => component.Text, "Ignored")
            .Add(component => component.Tone, Tone.Danger)
            .Add(component => component.Model, new StatusBadgeModel("Matches", Tone.Success)));

        IElement span = badge.Find("span");
        Assert.Equal("Matches", span.TextContent);
        Assert.Equal("badge text-bg-success", span.GetAttribute("class"));
    }

    [Fact]
    public void Render_CssClass_AppendsExtraClasses()
    {
        IRenderedComponent<StatusBadge> badge = _context.Render<StatusBadge>(parameters => parameters
            .Add(component => component.Text, "Upcoming")
            .Add(component => component.Tone, Tone.Info)
            .Add(component => component.CssClass, "ms-2 fs-6"));

        Assert.Equal("badge text-bg-info ms-2 fs-6", badge.Find("span").GetAttribute("class"));
    }
}
