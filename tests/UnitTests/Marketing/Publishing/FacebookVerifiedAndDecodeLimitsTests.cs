using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Tests for <see cref="ImageCheckResult.IsCompliantAndVerified"/>, <see cref="FacebookImageLimits"/> copying and <see cref="ImageDecodeLimits"/> validation.</summary>
public sealed class FacebookVerifiedAndDecodeLimitsTests
{
    private static readonly ImageFacts s_facts = new(1000, 1000, 100, ImageFileFormat.Jpeg);

    [Fact]
    public void IsCompliantAndVerified_AllLimitsUnverified_IsFalseWhileIsCompliantIsTrue()
    {
        ImageCheckResult result = FacebookImagePolicy.Check(s_facts, FacebookImageLimits.Unverified);

        Assert.True(result.IsCompliant);
        Assert.False(result.IsCompliantAndVerified);
    }

    [Fact]
    public void IsCompliantAndVerified_SomeLimitsUnverifiedAndNoViolation_IsFalse()
    {
        ImageCheckResult result = FacebookImagePolicy.Check(s_facts, new FacebookImageLimits(MaximumBytes: 1000));

        Assert.True(result.IsCompliant);
        Assert.False(result.IsCompliantAndVerified);
    }

    [Fact]
    public void IsCompliantAndVerified_EveryLimitSetAndMet_IsTrue()
    {
        ImageCheckResult result = FacebookImagePolicy.Check(s_facts, FullLimits());

        Assert.True(result.IsCompliantAndVerified);
    }

    [Fact]
    public void IsCompliantAndVerified_EveryLimitSetAndViolated_IsFalse()
    {
        ImageCheckResult result = FacebookImagePolicy.Check(new ImageFacts(1000, 1000, 5000, ImageFileFormat.Jpeg), FullLimits());

        Assert.False(result.IsCompliant);
        Assert.False(result.IsCompliantAndVerified);
    }

    [Fact]
    public void AcceptedFormats_CallerListMutatedAfterwards_LimitsUnchanged()
    {
        var formats = new List<ImageFileFormat> { ImageFileFormat.Jpeg };
        var limits = new FacebookImageLimits(AcceptedFormats: formats);

        formats.Add(ImageFileFormat.Png);
        formats[0] = ImageFileFormat.Other;

        Assert.Equal([ImageFileFormat.Jpeg], limits.AcceptedFormats);
        Assert.False(FacebookImagePolicy.Check(new ImageFacts(10, 10, 1, ImageFileFormat.Png), limits).IsCompliant);
    }

    [Fact]
    public void AcceptedFormats_CallerArrayMutatedAfterwards_LimitsUnchanged()
    {
        ImageFileFormat[] formats = [ImageFileFormat.Jpeg];
        var limits = new FacebookImageLimits(AcceptedFormats: formats);

        formats[0] = ImageFileFormat.Png;

        Assert.Equal([ImageFileFormat.Jpeg], limits.AcceptedFormats);
    }

    [Fact]
    public void Equals_SameValuesWithSeparateFormatLists_AreEqual()
    {
        var first = new FacebookImageLimits(new List<ImageFileFormat> { ImageFileFormat.Jpeg }, MaximumBytes: 5);
        var second = new FacebookImageLimits([ImageFileFormat.Jpeg], MaximumBytes: 5);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, new FacebookImageLimits([ImageFileFormat.Png], MaximumBytes: 5));
        Assert.NotEqual(first, new FacebookImageLimits(MaximumBytes: 5));
        Assert.Equal(FacebookImageLimits.Unverified, new FacebookImageLimits());
    }

    [Fact]
    public void AcceptedFormats_Unverified_StaysNull()
    {
        Assert.Null(FacebookImageLimits.Unverified.AcceptedFormats);
    }

    [Theory]
    [InlineData(0, 1, 1, 4)]
    [InlineData(-1, 1, 1, 4)]
    [InlineData(1, 0, 1, 4)]
    [InlineData(1, -5, 1, 4)]
    [InlineData(1, 1, 0, 4)]
    [InlineData(1, 1, -1, 4)]
    [InlineData(1, 1, 1, 0)]
    [InlineData(1, 1, 1, -4)]
    public void Constructor_NonPositiveLimit_Throws(int dimension, long pixels, long bytes, int bytesPerPixel)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ImageDecodeLimits(dimension, pixels, bytes, bytesPerPixel));
    }

    [Fact]
    public void Constructor_AllPositive_KeepsValues()
    {
        var limits = new ImageDecodeLimits(10, 20, 30, 4);

        Assert.Equal((10, 20L, 30L, 4), (limits.MaximumDimension, limits.MaximumPixelCount, limits.MaximumDecodedBytes, limits.BytesPerPixel));
        Assert.Equal(new ImageDecodeLimits(10, 20, 30, 4), limits);
    }

    [Fact]
    public void Default_Limits_ArePositive()
    {
        ImageDecodeLimits limits = ImageDecodeLimits.Default;

        Assert.True(limits.BytesPerPixel > 0 && limits.MaximumDimension > 0 && limits.MaximumPixelCount > 0 && limits.MaximumDecodedBytes > 0);
    }

    private static FacebookImageLimits FullLimits() => new(
        [ImageFileFormat.Jpeg, ImageFileFormat.Png],
        MaximumBytes: 1000,
        MinimumWidth: 200,
        MaximumWidth: 2000,
        MinimumAspectRatio: AspectRatio.FourToFive,
        MaximumAspectRatio: AspectRatio.OnePointNineOneToOne);
}
