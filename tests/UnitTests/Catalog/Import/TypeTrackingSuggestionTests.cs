using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class TypeTrackingSuggestionTests
{
    [Theory]
    [InlineData("Bread Board", "bread board")]
    [InlineData("  cutting board  ", "cutting board")]
    [InlineData("", "(no type)")]
    [InlineData("   ", "(no type)")]
    [InlineData(null, "(no type)")]
    public void TypeKey_Value_IsTrimmedLowercasedOrNoType(string? type, string expected)
    {
        Assert.Equal(expected, TypeTrackingSuggestion.TypeKey(type));
    }

    [Theory]
    [InlineData("Bread Board", TrackingMode.Serialized)]
    [InlineData("Charcuterie", TrackingMode.Serialized)]
    [InlineData("  cutting board  ", TrackingMode.Serialized)]
    [InlineData("Tray", TrackingMode.Quantity)]
    [InlineData("Charcuterie Tray", TrackingMode.Quantity)]
    [InlineData("", TrackingMode.Quantity)]
    [InlineData(null, TrackingMode.Quantity)]
    public void Suggest_Type_ReturnsExpectedMode(string? type, TrackingMode expected)
    {
        Assert.Equal(expected, TypeTrackingSuggestion.Suggest(type));
    }
}
