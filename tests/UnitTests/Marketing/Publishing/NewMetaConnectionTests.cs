using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

public sealed class NewMetaConnectionTests
{
    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("ABC")]
    [InlineData("ABCDE")]
    [InlineData("FAKE-META-USER-TOKEN-0123456789ABCDEF")]
    public void Constructor_TokenLastFourNotFourCharacters_Throws(string lastFour)
    {
        Assert.Throws<ArgumentException>(() => Create(lastFour));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("CDEF")]
    [InlineData("    ")]
    public void Constructor_TokenLastFourNullOrFourCharacters_IsAccepted(string? lastFour)
    {
        NewMetaConnection connection = Create(lastFour);

        Assert.Equal(lastFour, connection.TokenLastFour);
    }

    private static NewMetaConnection Create(string? lastFour) =>
        new(
            Guid.NewGuid(),
            MetaRoute.FacebookLogin,
            ConnectionState.Active,
            ConnectionState.Active,
            ["pages_manage_posts"],
            "long-lived",
            new DateTimeOffset(2027, 6, 1, 12, 0, 0, TimeSpan.Zero),
            null,
            null,
            null,
            null,
            lastFour,
            "fake-page-100",
            "fake-ig-200");
}
