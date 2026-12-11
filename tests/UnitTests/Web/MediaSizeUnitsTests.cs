using System.Globalization;
using PenguinPlank.Web.Administration;

namespace PenguinPlank.UnitTests.Web;

public sealed class MediaSizeUnitsTests
{
    [Theory]
    [InlineData(20_971_520L, "20")]
    [InlineData(209_715_200L, "200")]
    [InlineData(1_500_000L, "1.43")]
    public void ToMegabytes_StoredBytes_ReturnsDisplayValue(long bytes, string expected)
    {
        decimal megabytes = MediaSizeUnits.ToMegabytes(bytes);

        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), megabytes);
    }

    [Fact]
    public void ToMegabytes_WholeMegabytes_HasNoDecimals()
    {
        decimal megabytes = MediaSizeUnits.ToMegabytes(20_971_520L);

        Assert.Equal("20", megabytes.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ToBytes_WholeMegabytes_ReturnsExactBytes()
    {
        Assert.Equal(20_971_520L, MediaSizeUnits.ToBytes(20m));
    }

    [Fact]
    public void ToBytes_FractionalMegabytes_RoundsToNearestByte()
    {
        // 1.43 * 1,048,576 = 1,499,463.68, which rounds to 1,499,464.
        Assert.Equal(1_499_464L, MediaSizeUnits.ToBytes(1.43m));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.0000001")]
    public void ToBytes_EmptyNotPositiveOrBelowOneByte_ReturnsNull(string? megabytes)
    {
        decimal? value = megabytes is null ? null : decimal.Parse(megabytes, CultureInfo.InvariantCulture);

        Assert.Null(MediaSizeUnits.ToBytes(value));
    }

    [Fact]
    public void Resolve_UnchangedValue_KeepsLoadedBytes()
    {
        long? bytes = MediaSizeUnits.Resolve(1.43m, 1_500_000L);

        Assert.Equal(1_500_000L, bytes);
    }

    [Fact]
    public void Resolve_ChangedValue_ConvertsShownMegabytes()
    {
        long? bytes = MediaSizeUnits.Resolve(25m, 20_971_520L);

        Assert.Equal(26_214_400L, bytes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("-5")]
    public void Resolve_EmptyOrNotPositive_ReturnsNull(string? megabytes)
    {
        decimal? value = megabytes is null ? null : decimal.Parse(megabytes, CultureInfo.InvariantCulture);

        Assert.Null(MediaSizeUnits.Resolve(value, 20_971_520L));
    }
}
