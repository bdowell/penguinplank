using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Boundary tests for <see cref="InstagramImagePolicy"/> with the G1 default limits.</summary>
public sealed class InstagramImagePolicyTests
{
    private static readonly InstagramImageLimits s_limits = InstagramImageLimits.G1Defaults;

    [Fact]
    public void Check_ImageInsideEveryLimit_IsCompliant()
    {
        ImageCheckResult result = InstagramImagePolicy.Check(Jpeg(1080, 1350, 500_000), s_limits);

        Assert.True(result.IsCompliant);
        Assert.False(result.HasUnverifiedLimits);
    }

    [Theory]
    [InlineData(8_000_000, true)]
    [InlineData(8_000_001, false)]
    public void Check_ByteSizeAtBoundary_RejectsOnlyAboveMaximum(long byteSize, bool isCompliant)
    {
        ImageCheckResult result = InstagramImagePolicy.Check(Jpeg(1080, 1350, byteSize), s_limits);

        Assert.Equal(isCompliant, result.IsCompliant);
        Assert.All(result.Violations, v => Assert.Equal(ImageLimit.ByteSize, v.Limit));
    }

    [Theory]
    [InlineData(320, 400, true)]
    [InlineData(319, 398, false)]
    [InlineData(1440, 1800, true)]
    [InlineData(1441, 1801, false)]
    public void Check_WidthAtBoundary_InclusiveRange(int width, int height, bool isCompliant)
    {
        ImageCheckResult result = InstagramImagePolicy.Check(Jpeg(width, height, 1000), s_limits);

        Assert.Equal(isCompliant, result.IsCompliant);
    }

    [Fact]
    public void Check_WidthBelowMinimum_NamesMinimumWidth()
    {
        ImageCheckResult result = InstagramImagePolicy.Check(Jpeg(319, 398, 1000), s_limits);

        Assert.Equal([ImageLimit.MinimumWidth], result.Violations.Select(v => v.Limit));
    }

    [Fact]
    public void Check_WidthAboveMaximum_NamesMaximumWidth()
    {
        ImageCheckResult result = InstagramImagePolicy.Check(Jpeg(1441, 1801, 1000), s_limits);

        Assert.Equal([ImageLimit.MaximumWidth], result.Violations.Select(v => v.Limit));
    }

    [Theory]
    [InlineData(800, 1000, true)]
    [InlineData(796, 995, true)]
    [InlineData(800, 1001, false)]
    [InlineData(799, 1000, false)]
    public void Check_TallAspectAtFourToFive_IsInclusive(int width, int height, bool isCompliant)
    {
        ImageCheckResult result = InstagramImagePolicy.Check(Jpeg(width, height, 1000), s_limits);

        Assert.Equal(isCompliant, result.IsCompliant);
        Assert.All(result.Violations, v => Assert.Equal(ImageLimit.MinimumAspectRatio, v.Limit));
    }

    [Theory]
    [InlineData(1146, 600, true)]
    [InlineData(191, 100, true)]
    [InlineData(1145, 600, true)]
    [InlineData(1147, 600, false)]
    [InlineData(1440, 754, true)]
    [InlineData(1440, 753, false)]
    public void Check_WideAspectAtOnePointNineOne_IsInclusive(int width, int height, bool isCompliant)
    {
        ImageCheckResult result = InstagramImagePolicy.Check(Jpeg(width, height, 1000), s_limits);

        Assert.Equal(isCompliant, result.Violations.All(v => v.Limit != ImageLimit.MaximumAspectRatio));
    }

    [Fact]
    public void Check_AspectExactlyOnePointNineOneWithinWidth_IsCompliant()
    {
        ImageCheckResult result = InstagramImagePolicy.Check(Jpeg(1146, 600, 1000), s_limits);

        Assert.True(result.IsCompliant);
    }

    [Theory]
    [InlineData(ImageFileFormat.Mpo)]
    [InlineData(ImageFileFormat.Jps)]
    [InlineData(ImageFileFormat.Png)]
    [InlineData(ImageFileFormat.WebP)]
    [InlineData(ImageFileFormat.Unknown)]
    public void Check_NonStandardJpegFormat_RejectsFormat(ImageFileFormat format)
    {
        var facts = new ImageFacts(1080, 1350, 1000, format);

        ImageCheckResult result = InstagramImagePolicy.Check(facts, s_limits);

        Assert.Equal([ImageLimit.Format], result.Violations.Select(v => v.Limit));
    }

    [Fact]
    public void Check_SeveralViolations_ReportsEachLimit()
    {
        var facts = new ImageFacts(100, 1000, 9_000_000, ImageFileFormat.Mpo);

        ImageCheckResult result = InstagramImagePolicy.Check(facts, s_limits);

        Assert.Equal(
            [ImageLimit.Format, ImageLimit.ByteSize, ImageLimit.MinimumWidth, ImageLimit.MinimumAspectRatio],
            result.Violations.Select(v => v.Limit));
    }

    [Theory]
    [InlineData(0, 100, 10)]
    [InlineData(100, 0, 10)]
    [InlineData(-5, 100, 10)]
    [InlineData(1080, 1350, -1)]
    public void Check_InvalidMetadata_ReportsInvalidMetadata(int width, int height, long byteSize)
    {
        ImageCheckResult result = InstagramImagePolicy.Check(Jpeg(width, height, byteSize), s_limits);

        Assert.Contains(result.Violations, v => v.Limit == ImageLimit.InvalidMetadata);
    }

    [Fact]
    public void Check_CustomLimits_AreUsedInsteadOfDefaults()
    {
        var limits = s_limits with { MaximumBytes = 100 };

        ImageCheckResult result = InstagramImagePolicy.Check(Jpeg(1080, 1350, 101), limits);

        Assert.Equal([ImageLimit.ByteSize], result.Violations.Select(v => v.Limit));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void AspectRatio_NonPositivePart_Throws(int numerator, int denominator)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AspectRatio(numerator, denominator));
    }

    private static ImageFacts Jpeg(int width, int height, long byteSize) =>
        new(width, height, byteSize, ImageFileFormat.Jpeg);
}
