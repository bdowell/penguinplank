using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Tests for <see cref="ImageRemediationPolicy"/>.</summary>
public sealed class ImageRemediationPolicyTests
{
    private static readonly InstagramImageLimits s_limits = InstagramImageLimits.G1Defaults;
    private static readonly ImageDecodeLimits s_decodeLimits = ImageDecodeLimits.Default;
    private static readonly BackgroundColor s_white = new(255, 255, 255);

    [Theory]
    [InlineData(3000, 1000)]
    [InlineData(1000, 2000)]
    [InlineData(300, 375)]
    public void OfferChoices_OutOfRangeImage_OffersExactlyCropPadReplaceNoneSelected(int width, int height)
    {
        IReadOnlyList<ImageRemediationChoice> choices = ImageRemediationPolicy.OfferChoices(Source(width, height), s_limits);

        Assert.Equal(
            [ImageRemediationKind.Crop, ImageRemediationKind.Pad, ImageRemediationKind.Replace],
            choices.Select(c => c.Kind));
        Assert.All(choices, c => Assert.False(c.IsSelected));
    }

    [Theory]
    [InlineData(1080, 1350)]
    [InlineData(800, 1000)]
    [InlineData(1146, 600)]
    [InlineData(4000, 3500)]
    public void OfferChoices_InRangeImageIncludingDownscalable_OffersNoChoice(int width, int height)
    {
        Assert.Empty(ImageRemediationPolicy.OfferChoices(Source(width, height), s_limits));
    }

    [Fact]
    public void OfferChoices_WideImageWithValidAspectAboveMaximumWidth_OffersNoChoice()
    {
        Assert.Empty(ImageRemediationPolicy.OfferChoices(Source(4000, 2500), s_limits));
    }

    [Fact]
    public void OfferChoices_InvalidMetadata_OffersNoChoice()
    {
        Assert.Empty(ImageRemediationPolicy.OfferChoices(Source(0, 100), s_limits));
    }

    [Fact]
    public void PlanCrop_BoxWithinLimits_ReturnsPlanThatNeedsOwnerConfirmation()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanCrop(
            Source(3000, 1000),
            new CropBox(100, 0, 1000, 800),
            s_limits,
            s_decodeLimits);

        Assert.True(result.IsPlanned);
        TransformPlan plan = result.Plan!;
        Assert.Equal(ImageRemediationKind.Crop, plan.Kind);
        Assert.Equal(new CropBox(100, 0, 1000, 800), plan.SourceRegion);
        Assert.Equal((1000, 800), (plan.OutputWidth, plan.OutputHeight));
        Assert.Null(plan.Background);
        Assert.True(plan.RequiresOwnerConfirmation);
        Assert.Null(result.Rejection);
    }

    [Fact]
    public void PlanCrop_WideBoxAboveMaximumWidth_DownscalesPreservingAspect()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanCrop(
            Source(4000, 1000),
            new CropBox(0, 0, 1910, 1000),
            s_limits,
            s_decodeLimits);

        Assert.True(result.IsPlanned);
        Assert.Equal((1440, 754), (result.Plan!.OutputWidth, result.Plan.OutputHeight));
    }

    [Fact]
    public void PlanCrop_BoxStillTooWide_RejectsNamingAspectLimit()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanCrop(
            Source(4000, 1000),
            new CropBox(0, 0, 2000, 1000),
            s_limits,
            s_decodeLimits);

        Assert.False(result.IsPlanned);
        Assert.Equal(ImageRemediationRejectionReason.LimitViolated, result.Rejection!.Reason);
        Assert.Equal(ImageLimit.MaximumAspectRatio, result.Rejection.ViolatedLimit);
    }

    [Fact]
    public void PlanCrop_BoxNarrowerThanMinimumWidth_RejectsNamingWidthLimit()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanCrop(
            Source(4000, 1000),
            new CropBox(0, 0, 100, 100),
            s_limits,
            s_decodeLimits);

        Assert.Equal(ImageLimit.MinimumWidth, result.Rejection!.ViolatedLimit);
    }

    [Theory]
    [InlineData(-1, 0, 100, 100)]
    [InlineData(0, -1, 100, 100)]
    [InlineData(0, 0, 0, 100)]
    [InlineData(0, 0, 100, 0)]
    [InlineData(3901, 0, 100, 100)]
    [InlineData(0, 901, 100, 100)]
    [InlineData(0, 0, 4001, 100)]
    public void PlanCrop_BoxOutsideImage_RejectsAsInvalidCropBox(int x, int y, int width, int height)
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanCrop(
            Source(4000, 1000),
            new CropBox(x, y, width, height),
            s_limits,
            s_decodeLimits);

        Assert.Equal(ImageRemediationRejectionReason.InvalidCropBox, result.Rejection!.Reason);
    }

    [Fact]
    public void PlanCrop_InRangeImage_RejectsAsNotOutOfRange()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanCrop(
            Source(1080, 1350),
            new CropBox(0, 0, 1000, 1000),
            s_limits,
            s_decodeLimits);

        Assert.Equal(ImageRemediationRejectionReason.NotOutOfRange, result.Rejection!.Reason);
    }

    [Fact]
    public void PlanPad_TooWideImage_PadsHeightCentredAndDownscales()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanPad(Source(3000, 1000), s_white, s_limits, s_decodeLimits);

        Assert.True(result.IsPlanned);
        TransformPlan plan = result.Plan!;
        Assert.Equal(ImageRemediationKind.Pad, plan.Kind);
        Assert.Equal((3000, 1571), (plan.CanvasWidth, plan.CanvasHeight));
        Assert.Equal((0, 285), (plan.OffsetX, plan.OffsetY));
        Assert.Equal((1440, 754), (plan.OutputWidth, plan.OutputHeight));
        Assert.Equal(s_white, plan.Background);
        Assert.True(plan.RequiresOwnerConfirmation);
    }

    [Fact]
    public void PlanPad_TooTallImage_PadsWidthCentred()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanPad(Source(500, 1000), new BackgroundColor(1, 2, 3), s_limits, s_decodeLimits);

        TransformPlan plan = result.Plan!;
        Assert.Equal((800, 1000), (plan.CanvasWidth, plan.CanvasHeight));
        Assert.Equal((150, 0), (plan.OffsetX, plan.OffsetY));
        Assert.Equal((800, 1000), (plan.OutputWidth, plan.OutputHeight));
        Assert.Equal(new BackgroundColor(1, 2, 3), plan.Background);
    }

    [Fact]
    public void PlanPad_PaddedWidthStillBelowMinimum_RejectsNamingWidthLimit()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanPad(Source(300, 100), s_white, s_limits, s_decodeLimits);

        Assert.Equal(ImageRemediationRejectionReason.LimitViolated, result.Rejection!.Reason);
        Assert.Equal(ImageLimit.MinimumWidth, result.Rejection.ViolatedLimit);
    }

    [Fact]
    public void PlanPad_InRangeImage_RejectsAsNotOutOfRange()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanPad(Source(1080, 1350), s_white, s_limits, s_decodeLimits);

        Assert.Equal(ImageRemediationRejectionReason.NotOutOfRange, result.Rejection!.Reason);
    }

    [Fact]
    public void PlanPad_SourceExceedsDecodeLimits_RejectsBeforePlanning()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanPad(Source(30_000, 100), s_white, s_limits, s_decodeLimits);

        Assert.Equal(ImageRemediationRejectionReason.DecodeLimitExceeded, result.Rejection!.Reason);
        Assert.Equal(ImageLimit.DecodeDimension, result.Rejection.ViolatedLimit);
    }

    [Fact]
    public void PlanCrop_InvalidMetadata_RejectsAsInvalidMetadata()
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanCrop(
            Source(0, 0),
            new CropBox(0, 0, 1, 1),
            s_limits,
            s_decodeLimits);

        Assert.Equal(ImageRemediationRejectionReason.InvalidMetadata, result.Rejection!.Reason);
    }

    [Theory]
    [InlineData(3000, 1000)]
    [InlineData(1000, 3000)]
    [InlineData(6000, 1000)]
    public void PlanPad_AcceptedPlan_OutputSatisfiesInstagramGeometryLimits(int width, int height)
    {
        ImageRemediationResult result = ImageRemediationPolicy.PlanPad(Source(width, height), s_white, s_limits, s_decodeLimits);

        Assert.True(result.IsPlanned);
        var output = new ImageFacts(result.Plan!.OutputWidth, result.Plan.OutputHeight, 1, ImageFileFormat.Jpeg);
        Assert.True(InstagramImagePolicy.Check(output, s_limits).IsCompliant);
    }

    private static ImageFacts Source(int width, int height) => new(width, height, 1_000_000, ImageFileFormat.Jpeg);
}
