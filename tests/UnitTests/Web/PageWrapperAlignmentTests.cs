using AngleSharp.Dom;
using Bunit;
using PenguinPlank.Web.Pages.Operations;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Every page wrapper aligns its content to the left of the content area (requirement 3): no wrapper
/// centers itself with <c>container-xl</c>, the Sales frame keeps its narrow width without auto margins,
/// and the compact work screens keep their full-width layout.
/// </summary>
public sealed class PageWrapperAlignmentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Theory]
    [InlineData("Pages/Catalog/CatalogPage.razor")]
    [InlineData("Pages/Markets/MarketPage.razor")]
    [InlineData("Pages/Stock/StockPage.razor")]
    [InlineData("Pages/Operations/OpsPage.razor")]
    [InlineData("Pages/Sales/SalesShell.razor.css")]
    public void PageWrapperSource_DoesNotUseContainerXl(string relativePath)
    {
        string source = ReadWebSource(relativePath);

        Assert.DoesNotContain("container-xl", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SalesShellStyles_KeepNarrowWidthWithoutCentering()
    {
        string css = ReadWebSource("Pages/Sales/SalesShell.razor.css");

        Assert.DoesNotContain("margin: 0 auto", css, StringComparison.Ordinal);
        Assert.Contains("max-width: 48rem", css, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_Compact_KeepsFullWidthContainer()
    {
        IElement section = RenderOpsPage(compact: true);

        Assert.Contains("container-fluid", section.ClassList);
        Assert.Contains("ops-page", section.ClassList);
    }

    [Fact]
    public void Render_NotCompact_HasNoContainerClass()
    {
        IElement section = RenderOpsPage(compact: false);

        Assert.DoesNotContain(section.ClassList, name => name.StartsWith("container", StringComparison.Ordinal));
        Assert.Equal("ops-page px-2", section.GetAttribute("class"));
    }

    private IElement RenderOpsPage(bool compact)
    {
        IRenderedComponent<OpsPage> page = _context.Render<OpsPage>(parameters => parameters
            .Add(component => component.Title, "Workflows")
            .Add(component => component.Compact, compact));
        return page.Find("section");
    }

    private static string ReadWebSource(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PenguinPlank.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        string path = Path.Combine([directory.FullName, "src", "PenguinPlank.Web", .. relativePath.Split('/')]);
        return File.ReadAllText(path);
    }
}
