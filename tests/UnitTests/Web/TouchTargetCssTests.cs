using System.Text.RegularExpressions;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Checks the shared touch-target rules of app.css (requirement 10.1).</summary>
public sealed class TouchTargetCssTests
{
    private const string MinimumSize = "44px";

    [Theory]
    [InlineData(".touch-target", true)]
    [InlineData(".touch-target-check", true)]
    [InlineData(".touch-target-label", true)]
    [InlineData(".touch-target-switch", false)]
    public void TouchTargetRule_Declared_HasMinimumSizeOf44Pixels(string selector, bool hasMinimumWidth)
    {
        var css = File.ReadAllText(FindAppCssPath());

        var declarations = ReadDeclarations(css, selector);

        Assert.Contains("min-height: " + MinimumSize, declarations, StringComparison.Ordinal);
        if (hasMinimumWidth)
        {
            Assert.Contains("min-width: " + MinimumSize, declarations, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CoarsePointerRule_Declared_RaisesToolbarControlsToTheMinimumHeight()
    {
        var css = File.ReadAllText(FindAppCssPath());

        var match = Regex.Match(css, @"@media \(pointer: coarse\)\s*\{[^}]*#queue-toolbar \.btn[^}]*min-height:\s*44px");

        Assert.True(match.Success, "No (pointer: coarse) rule gives the queue toolbar controls min-height 44px");
    }

    private static string ReadDeclarations(string css, string selector)
    {
        var match = Regex.Match(css, @"(?m)^" + Regex.Escape(selector) + @"\s*\{([^}]*)\}");
        Assert.True(match.Success, $"{selector} is not declared in app.css");
        return match.Groups[1].Value;
    }

    private static string FindAppCssPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PenguinPlank.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "src", "PenguinPlank.Web", "wwwroot", "css", "app.css");
    }
}
