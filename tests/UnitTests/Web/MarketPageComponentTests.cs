using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Web.Pages.Markets;

namespace PenguinPlank.UnitTests.Web;

public sealed class MarketPageComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Theory]
    [InlineData("events", true)]
    [InlineData("events", false)]
    [InlineData("events/new", true)]
    [InlineData("events/0b6c1f9e-0000-0000-0000-000000000000/packing", true)]
    public void Render_OnAnEventRoute_RendersNoNestedTabs(string route, bool showNewEvent)
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo(route);

        IRenderedComponent<MarketPage> page = RenderEventsPage(showNewEvent);

        Assert.Empty(page.FindAll(".nav-tabs"));
        Assert.Empty(page.FindAll("nav"));
    }

    [Fact]
    public void Render_ForTheOwner_ShowsTheNewEventButtonNextToTheHeading()
    {
        IRenderedComponent<MarketPage> page = RenderEventsPage(showNewEvent: true);

        IElement button = page.Find("a#new-event");
        Assert.Equal("New event", button.TextContent.Trim());
        Assert.Equal("events/new", button.GetAttribute("href"));
        Assert.Contains("btn-primary", button.ClassList);
        IElement header = Assert.IsAssignableFrom<IElement>(button.ParentElement);
        Assert.Contains("d-flex", header.ClassList);
        Assert.NotNull(header.QuerySelector("h1#market-heading"));
    }

    [Fact]
    public void Render_ForStaff_OffersNoNewEventButton()
    {
        IRenderedComponent<MarketPage> page = RenderEventsPage(showNewEvent: false);

        Assert.Empty(page.FindAll("#new-event"));
        Assert.DoesNotContain("New event", page.Markup, StringComparison.Ordinal);
        Assert.Equal("Events", page.Find("h1#market-heading").TextContent);
    }

    [Fact]
    public void Render_Wrapper_IsLeftAlignedWithoutAContainer()
    {
        IRenderedComponent<MarketPage> page = RenderEventsPage(showNewEvent: false);

        IElement section = page.Find("section.market-page");
        Assert.DoesNotContain("container-xl", section.ClassList);
        Assert.Contains("px-2", section.ClassList);
    }

    private IRenderedComponent<MarketPage> RenderEventsPage(bool showNewEvent) =>
        _context.Render<MarketPage>(parameters => parameters
            .Add(component => component.Title, "Events")
            .Add(component => component.ShowNewEvent, showNewEvent));
}
