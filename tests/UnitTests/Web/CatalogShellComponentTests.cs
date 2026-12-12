using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Web.Pages.Catalog;

namespace PenguinPlank.UnitTests.Web;

public sealed class CatalogShellComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Theory]
    [InlineData("catalog/products")]
    [InlineData("catalog/products/new")]
    [InlineData("catalog/variants")]
    [InlineData("catalog/import")]
    public void CatalogPage_OnACatalogRoute_RendersNoNestedTabs(string route)
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo(route);

        IRenderedComponent<CatalogPage> page = _context.Render<CatalogPage>(parameters => parameters
            .Add(component => component.Title, "Title")
            .Add(component => component.Description, "What this page is for."));

        Assert.Empty(page.FindAll(".nav-tabs"));
        Assert.Empty(page.FindAll("nav"));
        Assert.Equal("Title", page.Find("h1#catalog-heading").TextContent);
        Assert.Equal("What this page is for.", page.Find("p.page-intro").TextContent);
    }

    [Theory]
    [InlineData("error", true, "alert-danger", "alert")]
    [InlineData("warning", false, "alert-warning", "status")]
    [InlineData("success", false, "alert-success", "status")]
    public void CatalogBanner_Message_UsesTheBootstrapAlertForItsToneAndKeepsTheLiveRegion(
        string tone, bool isError, string expectedClass, string expectedRole)
    {
        IRenderedComponent<CatalogBanner> banner = _context.Render<CatalogBanner>(parameters => parameters
            .Add(component => component.Message, "Saved.")
            .Add(component => component.Tone, tone)
            .Add(component => component.IsError, isError));

        Assert.Contains(expectedClass, banner.Find(".alert").ClassList);
        Assert.Equal(expectedRole, banner.Find("[aria-live]").GetAttribute("role"));
    }

    [Fact]
    public void CatalogBanner_NoMessage_KeepsTheLiveRegionButShowsNoAlert()
    {
        IRenderedComponent<CatalogBanner> banner = _context.Render<CatalogBanner>();

        Assert.NotNull(banner.Find("[aria-live]"));
        Assert.Empty(banner.FindAll(".alert"));
    }

    [Fact]
    public void CatalogPager_FirstOfSeveralPages_DisablesPreviousAndRaisesNext()
    {
        int next = 0;
        IRenderedComponent<CatalogPager> pager = _context.Render<CatalogPager>(parameters => parameters
            .Add(component => component.Label, "Variants")
            .Add(component => component.PageNumber, 1)
            .Add(component => component.TotalCount, 45)
            .Add(component => component.HasPrevious, false)
            .Add(component => component.HasNext, true)
            .Add(component => component.OnNext, () => next++));

        Assert.True(pager.FindAll("button").Single(button => button.TextContent == "Previous page").HasAttribute("disabled"));
        pager.FindAll("button").Single(button => button.TextContent == "Next page").Click();

        Assert.Equal(1, next);
        Assert.Contains("Page 1, 45 results", pager.Markup, StringComparison.Ordinal);
    }
}
