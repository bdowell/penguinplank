using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Tests for <see cref="FacebookImagePolicy"/> and <see cref="ImageDecodeLimitPolicy"/>.</summary>
public sealed class FacebookAndDecodeImagePolicyTests
{
    [Fact]
    public void Check_AllLimitsUnverified_IsCompliantAndListsEveryUnverifiedLimit()
    {
        var facts = new ImageFacts(1, 50_000, long.MaxValue, ImageFileFormat.Other);

        ImageCheckResult result = FacebookImagePolicy.Check(facts, FacebookImageLimits.Unverified);

        Assert.True(result.IsCompliant);
        Assert.Equal(
            [
                ImageLimit.Format,
                ImageLimit.ByteSize,
                ImageLimit.MinimumWidth,
                ImageLimit.MaximumWidth,
                ImageLimit.MinimumAspectRatio,
                ImageLimit.MaximumAspectRatio,
            ],
            result.UnverifiedLimits);
    }

    [Fact]
    public void Check_FullyConfiguredLimitsAndInsideImage_IsCompliantWithNoUnverifiedNotes()
    {
        ImageCheckResult result = FacebookImagePolicy.Check(
            new ImageFacts(1000, 1000, 100, ImageFileFormat.Jpeg),
            FullLimits());

        Assert.True(result.IsCompliant);
        Assert.False(result.HasUnverifiedLimits);
    }

    [Fact]
    public void Check_ConfiguredByteLimit_EvaluatesInclusiveBoundaryAndKeepsOthersUnverified()
    {
        var limits = new FacebookImageLimits(MaximumBytes: 100);

        ImageCheckResult atLimit = FacebookImagePolicy.Check(new ImageFacts(10, 10, 100, ImageFileFormat.Png), limits);
        ImageCheckResult overLimit = FacebookImagePolicy.Check(new ImageFacts(10, 10, 101, ImageFileFormat.Png), limits);

        Assert.True(atLimit.IsCompliant);
        Assert.Equal([ImageLimit.ByteSize], overLimit.Violations.Select(v => v.Limit));
        Assert.DoesNotContain(ImageLimit.ByteSize, overLimit.UnverifiedLimits);
        Assert.True(overLimit.HasUnverifiedLimits);
    }

    [Fact]
    public void Check_ConfiguredFormatList_RejectsFormatOutsideList()
    {
        var limits = new FacebookImageLimits(AcceptedFormats: [ImageFileFormat.Jpeg, ImageFileFormat.Png]);

        ImageCheckResult result = FacebookImagePolicy.Check(new ImageFacts(10, 10, 1, ImageFileFormat.WebP), limits);

        Assert.Equal([ImageLimit.Format], result.Violations.Select(v => v.Limit));
    }

    [Fact]
    public void Check_ConfiguredWidthAndAspect_ReportsEachViolation()
    {
        ImageCheckResult tooNarrow = FacebookImagePolicy.Check(new ImageFacts(99, 99, 1, ImageFileFormat.Jpeg), FullLimits());
        ImageCheckResult tooWide = FacebookImagePolicy.Check(new ImageFacts(2001, 1000, 1, ImageFileFormat.Jpeg), FullLimits());
        ImageCheckResult tooTall = FacebookImagePolicy.Check(new ImageFacts(500, 1001, 1, ImageFileFormat.Jpeg), FullLimits());

        Assert.Equal([ImageLimit.MinimumWidth], tooNarrow.Violations.Select(v => v.Limit));
        Assert.Equal([ImageLimit.MaximumWidth, ImageLimit.MaximumAspectRatio], tooWide.Violations.Select(v => v.Limit));
        Assert.Equal([ImageLimit.MinimumAspectRatio], tooTall.Violations.Select(v => v.Limit));
    }

    [Fact]
    public void Check_InvalidDimensions_ReportsInvalidMetadata()
    {
        ImageCheckResult result = FacebookImagePolicy.Check(new ImageFacts(0, 0, 1, ImageFileFormat.Jpeg), FacebookImageLimits.Unverified);

        Assert.Equal([ImageLimit.InvalidMetadata], result.Violations.Select(v => v.Limit));
    }

    [Theory]
    [InlineData(6324, 6324, true)]
    [InlineData(6325, 6325, false)]
    public void Check_PixelCountAtBoundary_RejectsAboveMaximum(int width, int height, bool isAllowed)
    {
        IReadOnlyList<ImageViolation> violations = ImageDecodeLimitPolicy.Check(
            new ImageFacts(width, height, 1, ImageFileFormat.Png),
            ImageDecodeLimits.Default);

        Assert.Equal(isAllowed, violations.Count == 0);
    }

    [Theory]
    [InlineData(16_384, 1, true)]
    [InlineData(16_385, 1, false)]
    [InlineData(1, 16_385, false)]
    public void Check_DimensionAtBoundary_RejectsAboveMaximum(int width, int height, bool isAllowed)
    {
        IReadOnlyList<ImageViolation> violations = ImageDecodeLimitPolicy.Check(
            new ImageFacts(width, height, 1, ImageFileFormat.Png),
            ImageDecodeLimits.Default);

        Assert.Equal(isAllowed, violations.Count == 0);
    }

    [Theory]
    [InlineData(999, 1, true)]
    [InlineData(1000, 1, false)]
    public void Check_DecodedBytesAtBoundary_RejectsAboveMaximum(int width, int height, bool isAllowed)
    {
        var limits = new ImageDecodeLimits(10_000, 1_000_000, 3_999, 4);

        IReadOnlyList<ImageViolation> violations = ImageDecodeLimitPolicy.Check(
            new ImageFacts(width, height, 1, ImageFileFormat.Png),
            limits);

        Assert.Equal(isAllowed, violations.Count == 0);
        Assert.All(violations, v => Assert.Equal(ImageLimit.DecodedBytes, v.Limit));
    }

    [Fact]
    public void Check_DecompressionBombHeader_ReportsAllDecodeLimitsWithoutOverflow()
    {
        var facts = new ImageFacts(int.MaxValue, int.MaxValue, 1_000, ImageFileFormat.Png);

        IReadOnlyList<ImageViolation> violations = ImageDecodeLimitPolicy.Check(facts, ImageDecodeLimits.Default);

        Assert.Equal(
            [ImageLimit.DecodeDimension, ImageLimit.DecodePixelCount, ImageLimit.DecodedBytes],
            violations.Select(v => v.Limit));
    }

    [Fact]
    public void CheckDecodeLimits_InvalidDimensions_ReportsInvalidMetadata()
    {
        IReadOnlyList<ImageViolation> violations = ImageDecodeLimitPolicy.Check(
            new ImageFacts(0, 10, 1, ImageFileFormat.Png),
            ImageDecodeLimits.Default);

        Assert.Equal([ImageLimit.InvalidMetadata], violations.Select(v => v.Limit));
    }

    private static FacebookImageLimits FullLimits() =>
        new(
            [ImageFileFormat.Jpeg],
            1_000,
            100,
            2_000,
            new AspectRatio(1, 2),
            new AspectRatio(2, 1));
}
