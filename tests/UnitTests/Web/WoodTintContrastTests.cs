using System.Globalization;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace PenguinPlank.UnitTests.Web;

public sealed class WoodTintContrastTests
{
    private const double MinimumContrastRatio = 4.5;

    private readonly ITestOutputHelper _output;

    public WoodTintContrastTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Theory]
    [InlineData("cherry")]
    [InlineData("walnut")]
    [InlineData("maple")]
    public void WoodTint_Pair_MeetsWcagAaContrast(string species)
    {
        var css = File.ReadAllText(FindAppCssPath());

        var background = ReadColor(css, $"--pp-wood-{species}-bg");
        var foreground = ReadColor(css, $"--pp-wood-{species}-fg");
        var ratio = ContrastRatio(background, foreground);

        _output.WriteLine($"{species}: {ratio:F2}:1");
        Assert.True(ratio >= MinimumContrastRatio, $"{species} contrast {ratio:F2}:1 is below {MinimumContrastRatio}:1");
    }

    [Fact]
    public void ContrastRatio_BlackOnWhite_IsTwentyOne()
    {
        var ratio = ContrastRatio((0, 0, 0), (255, 255, 255));

        Assert.Equal(21.0, ratio, 2);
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

    private static (int R, int G, int B) ReadColor(string css, string variableName)
    {
        var match = Regex.Match(css, Regex.Escape(variableName) + @"\s*:\s*#([0-9a-fA-F]{6})\s*;");
        Assert.True(match.Success, $"{variableName} is not defined as a #rrggbb color in app.css");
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
