using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Tests that <see cref="ImageRemediationPolicy.OfferChoices"/> offers only choices that can succeed.</summary>
public sealed class ImageRemediationChoicesTests
{
    private static readonly InstagramImageLimits s_limits = InstagramImageLimits.G1Defaults;

    [Theory]
    [InlineData(300, 375)]
    [InlineData(300, 250)]
    [InlineData(319, 319)]
    [InlineData(100, 100)]
    public void OfferChoices_BelowMinimumWidthWithRatioInRange_OffersOnlyReplace(int width, int height)
    {
        IReadOnlyList<ImageRemediationChoice> choices = ImageRemediationPolicy.OfferChoices(Source(width, height), s_limits);

        ImageRemediationChoice only = Assert.Single(choices);
        Assert.Equal(ImageRemediationKind.Replace, only.Kind);
        Assert.False(only.IsSelected);
    }

    [Theory]
    [InlineData(300, 100)]
    [InlineData(100, 300)]
    public void OfferChoices_NeitherCropNorPadCanReachMinimumWidth_OffersOnlyReplace(int width, int height)
    {
        IReadOnlyList<ImageRemediationChoice> choices = ImageRemediationPolicy.OfferChoices(Source(width, height), s_limits);

        Assert.Equal([ImageRemediationKind.Replace], choices.Select(choice => choice.Kind));
    }

    [Fact]
    public void OfferChoices_TooWideAndShortButWideEnough_OffersPadAndReplaceButNotCrop()
    {
        // 3000 x 100: the widest in-range crop is 191 pixels, below 320, but padding makes 3000 x 1571.
        IReadOnlyList<ImageRemediationChoice> choices = ImageRemediationPolicy.OfferChoices(Source(3000, 100), s_limits);

        Assert.Equal([ImageRemediationKind.Pad, ImageRemediationKind.Replace], choices.Select(choice => choice.Kind));
        Assert.True(ImageRemediationPolicy.PlanPad(Source(3000, 100), new BackgroundColor(0, 0, 0), s_limits, ImageDecodeLimits.Default).IsPlanned);
    }

    [Theory]
    [InlineData(3000, 1000)]
    [InlineData(1000, 2000)]
    [InlineData(320, 500)]
    public void OfferChoices_AspectRatioProblemThatCropAndPadFix_OffersCropPadReplaceNoneSelected(int width, int height)
    {
        IReadOnlyList<ImageRemediationChoice> choices = ImageRemediationPolicy.OfferChoices(Source(width, height), s_limits);

        Assert.Equal(
            [ImageRemediationKind.Crop, ImageRemediationKind.Pad, ImageRemediationKind.Replace],
            choices.Select(choice => choice.Kind));
        Assert.All(choices, choice => Assert.False(choice.IsSelected));
    }

    [Fact]
    public void OfferChoices_ChoiceOffered_PlanSucceedsForThatChoice()
    {
        ImageFacts facts = Source(1000, 2000);

        Assert.True(ImageRemediationPolicy.PlanPad(facts, new BackgroundColor(1, 2, 3), s_limits, ImageDecodeLimits.Default).IsPlanned);
        Assert.True(ImageRemediationPolicy.PlanCrop(facts, new CropBox(0, 0, 1000, 1250), s_limits, ImageDecodeLimits.Default).IsPlanned);
    }

    [Fact]
    public void OfferChoices_HugeTooWideImage_DoesNotThrow()
    {
        IReadOnlyList<ImageRemediationChoice> choices = ImageRemediationPolicy.OfferChoices(
            Source(int.MaxValue, 1),
            s_limits);

        Assert.Contains(choices, choice => choice.Kind == ImageRemediationKind.Replace);
    }

    private static ImageFacts Source(int width, int height) => new(width, height, 1_000_000, ImageFileFormat.Jpeg);
}
