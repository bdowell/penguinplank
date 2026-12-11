using System.Globalization;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace PenguinPlank.UnitTests.Web;

public sealed class BadgeContrastTests
{
    private const double MinimumContrastRatio = 4.5;
    private const string DarkTextVariable = "--pp-badge-dark-text";
    private const string DangerBackgroundVariable = "--pp-badge-danger-bg";

    private static readonly (int R, int G, int B) s_white = (255, 255, 255);

    private readonly ITestOutputHelper _output;

    public BadgeContrastTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Theory]
    [InlineData("success")]
    [InlineData("info")]
    [InlineData("warning")]
    public void DarkText_OnThemeBadge_MeetsWcagAaContrast(string tone)
    {
        var background = ReadColor(ReadThemeCss(), $"--bs-{tone}");
        var foreground = ReadColor(ReadAppCss(), DarkTextVariable);

        var ratio = ContrastRatio(background, foreground);

        _output.WriteLine($"{tone}: {ratio:F2}:1");
        Assert.True(ratio >= MinimumContrastRatio, $"{tone} badge contrast {ratio:F2}:1 is below {MinimumContrastRatio}:1");
    }

    [Fact]
    public void WhiteText_OnDangerBadge_MeetsWcagAaContrast()
    {
        var background = ReadColor(ReadAppCss(), DangerBackgroundVariable);

        var ratio = ContrastRatio(background, s_white);

        _output.WriteLine($"danger: {ratio:F2}:1");
        Assert.True(ratio >= MinimumContrastRatio, $"danger badge contrast {ratio:F2}:1 is below {MinimumContrastRatio}:1");
    }

    [Fact]
    public void AppCss_BadgeOverrides_AreScopedToBadges()
    {
        var css = ReadAppCss();

        Assert.Matches(@"\.badge\.text-bg-success\s*,\s*\.badge\.text-bg-info\s*,\s*\.badge\.text-bg-warning\s*\{\s*color\s*:\s*var\(" + Regex.Escape(DarkTextVariable) + @"\)\s*!important\s*;", css);
        Assert.Matches(@"\.badge\.text-bg-danger\s*\{\s*background-color\s*:\s*var\(" + Regex.Escape(DangerBackgroundVariable) + @"\)\s*!important\s*;\s*color\s*:\s*#fff\s*!important\s*;", css);
        Assert.DoesNotMatch(@"(^|[\s,}])\.text-bg-(success|info|warning|danger)\b", css);
    }

    private static string ReadAppCss()
    {
        return File.ReadAllText(Path.Combine(FindRepositoryRoot(), "src", "PenguinPlank.Web", "wwwroot", "css", "app.css"));
    }

    private static string ReadThemeCss()
    {
        return File.ReadAllText(Path.Combine(FindRepositoryRoot(), "src", "PenguinPlank.Web", "wwwroot", "lib", "bootswatch", "flatly", "bootstrap.min.css"));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PenguinPlank.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory.FullName;
    }

    private static (int R, int G, int B) ReadColor(string css, string variableName)
    {
        var match = Regex.Match(css, Regex.Escape(variableName) + @"\s*:\s*#([0-9a-fA-F]{6})\s*[;}]");
        Assert.True(match.Success, $"{variableName} is not defined as a #rrggbb color");
        var hex = match.Groups[1].Value;
        return (
            int.Parse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(hex[4..], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    private static double ContrastRatio((int R, int G, int B) first, (int R, int G, int B) second)
    {
        var firstLuminance = RelativeLuminance(first);
        var secondLuminance = RelativeLuminance(second);
        var lighter = Math.Max(firstLuminance, secondLuminance);
        var darker = Math.Min(firstLuminance, secondLuminance);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance((int R, int G, int B) color)
    {
        return (0.2126 * Linearize(color.R)) + (0.7152 * Linearize(color.G)) + (0.0722 * Linearize(color.B));
    }

    private static double Linearize(int channel)
    {
        var value = channel / 255.0;
        return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
