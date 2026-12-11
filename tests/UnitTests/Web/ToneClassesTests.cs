using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.UnitTests.Web;

public sealed class ToneClassesTests
{
    [Theory]
    [InlineData(Tone.Danger, "text-bg-danger")]
    [InlineData(Tone.Warning, "text-bg-warning")]
    [InlineData(Tone.Success, "text-bg-success")]
    [InlineData(Tone.Info, "text-bg-info")]
    [InlineData(Tone.Neutral, "text-bg-light border")]
    public void Badge_EachTone_ReturnsBootstrapClasses(Tone tone, string expected)
    {
        string classes = ToneClasses.Badge(tone);

        Assert.Equal(expected, classes);
    }

    [Fact]
    public void Badge_UndefinedTone_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ToneClasses.Badge((Tone)99));
    }
}
