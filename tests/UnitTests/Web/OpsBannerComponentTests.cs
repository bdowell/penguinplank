using Bunit;
using PenguinPlank.Web.Pages.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class OpsBannerComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Theory]
    [InlineData("error", true, "alert-danger", "alert")]
    [InlineData("warning", false, "alert-warning", "status")]
    [InlineData("success", false, "alert-success", "status")]
    public void Render_Message_UsesTheBootstrapAlertForItsToneAndKeepsTheLiveRegion(
        string tone, bool isError, string expectedClass, string expectedRole)
    {
        IRenderedComponent<OpsBanner> banner = _context.Render<OpsBanner>(parameters => parameters
            .Add(component => component.Message, "Something happened.")
            .Add(component => component.Tone, tone)
            .Add(component => component.IsError, isError));

        Assert.Contains(expectedClass, banner.Find(".alert").ClassList);
        Assert.Equal(expectedRole, banner.Find("[aria-live]").GetAttribute("role"));
        Assert.Equal("Something happened.", banner.Find(".alert p").TextContent);
    }

    [Fact]
    public void Render_NoMessage_KeepsTheLiveRegionButShowsNoAlert()
    {
        IRenderedComponent<OpsBanner> banner = _context.Render<OpsBanner>();

        Assert.NotNull(banner.Find("[aria-live]"));
        Assert.Empty(banner.FindAll(".alert"));
    }

    [Fact]
    public void Render_WithActions_ShowsThemInsideTheAlert()
    {
        IRenderedComponent<OpsBanner> banner = _context.Render<OpsBanner>(parameters => parameters
            .Add(component => component.Message, "Failed.")
            .Add(component => component.Tone, "error")
            .Add(component => component.IsError, true)
            .Add(component => component.Actions, builder => builder.AddMarkupContent(0, "<button type=\"button\" class=\"btn btn-secondary\">Try again</button>")));

        Assert.Equal("Try again", banner.Find(".alert button").TextContent);
    }
}
