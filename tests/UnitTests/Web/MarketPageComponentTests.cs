using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Web.Pages.Markets;

namespace PenguinPlank.UnitTests.Web;

public sealed class MarketPageComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Render_OnTheEventsList_MarksTheEventsTabActive()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("events");

        IRenderedComponent<MarketPage> page = _context.Render<MarketPage>(parameters => parameters
            .Add(component => component.Title, "Events")
            .Add(component => component.ShowNewEvent, true));

        Assert.Equal(["Events"], page.FindAll("ul.nav-tabs a.nav-link.active").Select(link => link.TextContent.Trim()));
        Assert.Equal(2, page.FindAll("ul.nav-tabs a.nav-link").Count);
    }

    [Fact]
    public void Render_OnTheNewEventPage_MarksOnlyTheNewEventTabActive()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("events/new");

        IRenderedComponent<MarketPage> page = _context.Render<MarketPage>(parameters => parameters
            .Add(component => component.Title, "New event")
            .Add(component => component.ShowNewEvent, true));

        Assert.Equal(["New event"], page.FindAll("ul.nav-tabs a.nav-link.active").Select(link => link.TextContent.Trim()));
    }

    [Fact]
    public void Render_ForStaff_OffersNoNewEventTab()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("events");

        IRenderedComponent<MarketPage> page = _context.Render<MarketPage>(parameters => parameters
            .Add(component => component.Title, "Events")
            .Add(component => component.ShowNewEvent, false));

        Assert.Single(page.FindAll("ul.nav-tabs a.nav-link"));
    }

    [Fact]
    public void Render_OnADetailPage_KeepsTheEventsTabInactiveBecauseItOnlyMatchesTheList()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo($"events/{Guid.NewGuid()}");

        IRenderedComponent<MarketPage> page = _context.Render<MarketPage>(parameters => parameters
            .Add(component => component.Title, "Event")
            .Add(component => component.ShowNewEvent, true));

        Assert.Empty(page.FindAll("ul.nav-tabs a.nav-link.active"));
    }
}
