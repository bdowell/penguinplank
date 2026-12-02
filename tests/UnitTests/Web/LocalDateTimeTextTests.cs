using System.Globalization;
using PenguinPlank.Web.Markets;

namespace PenguinPlank.UnitTests.Web;

public sealed class LocalDateTimeTextTests
{
    [Theory]
    [InlineData("2026-10-01T09:00", 2026, 10, 1, 9, 0, 0)]
    [InlineData("2026-10-01T09:00:30", 2026, 10, 1, 9, 0, 30)]
    [InlineData(" 2026-12-31T23:59 ", 2026, 12, 31, 23, 59, 0)]
    public void Parse_BrowserValue_ReturnsLocalDateTime(string text, int year, int month, int day, int hour, int minute, int second)
    {
        DateTime? parsed = LocalDateTimeText.Parse(text);

        Assert.Equal(new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified), parsed);
        Assert.Equal(DateTimeKind.Unspecified, parsed!.Value.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("10/01/2026 9:00 AM")]
    [InlineData("2026-13-01T09:00")]
    public void Parse_BlankOrInvalid_ReturnsNull(string? text)
    {
        Assert.Null(LocalDateTimeText.Parse(text));
    }

    [Fact]
    public void Parse_NonInvariantCurrentCulture_StillParsesTheBrowserFormat()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            Assert.Equal(new DateTime(2026, 10, 1, 9, 0, 0), LocalDateTimeText.Parse("2026-10-01T09:00"));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Format_Value_ReturnsBrowserFormatAndRoundTrips()
    {
        DateTime value = new(2026, 5, 2, 17, 45, 0, DateTimeKind.Unspecified);

        string text = LocalDateTimeText.Format(value);

        Assert.Equal("2026-05-02T17:45", text);
        Assert.Equal(value, LocalDateTimeText.Parse(text));
    }

    [Fact]
    public void Format_Null_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, LocalDateTimeText.Format(null));
    }
}
