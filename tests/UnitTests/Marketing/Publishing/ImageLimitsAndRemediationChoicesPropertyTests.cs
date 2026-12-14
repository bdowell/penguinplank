using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 13: Image limits and remediation choices**
/// <para>
/// For any image facts, <see cref="InstagramImagePolicy.Check"/> reports no violation if and only if the format is
/// standard JPEG, the size is at most 8 MB, the width is 320 to 1440 and the aspect ratio is 4:5 to 1.91:1. For any image
/// facts whose aspect ratio is out of range, <see cref="ImageRemediationPolicy.OfferChoices"/> returns exactly the choices
/// Crop, Pad and Replace with none marked selected and produces no output image. For any Owner-supplied crop box or
/// background colour, <see cref="ImageRemediationPolicy.PlanCrop"/> and <see cref="ImageRemediationPolicy.PlanPad"/> return
/// a plan whose output satisfies <see cref="InstagramImagePolicy.Check"/>, or a rejection that names a violated limit.
/// </para>
/// Validates: Requirements 10.1, 10.2, 10.3, 10.4, 10.10, 10.13
/// </summary>
public sealed class ImageLimitsAndRemediationChoicesPropertyTests
{
    private const int Iterations = 1000;
    private const long EightMegabytes = 8_000_000;

    private static readonly InstagramImageLimits s_limits = InstagramImageLimits.G1Defaults;

    private static readonly Gen<long> s_genByteSize = Gen.Frequency(
        (3, Gen.OneOfConst(0L, 1L, EightMegabytes - 1, EightMegabytes, EightMegabytes + 1, -1L)),
        (3, Gen.Long[0L, 2 * EightMegabytes]));

    private static readonly Gen<ImageFileFormat> s_genFormat = Gen.Frequency(
        (4, Gen.Const(ImageFileFormat.Jpeg)),
        (2, Gen.Enum<ImageFileFormat>()));

    private static readonly Gen<ImageFacts> s_genFacts = GenFacts(widthMaximum: 2000, heightMaximum: 4000);

    // Wider dimensions reach the decode limits and the downscale path of the transform plan.
    private static readonly Gen<ImageFacts> s_genPlanFacts = Gen.Frequency(
        (4, GenFacts(widthMaximum: 2000, heightMaximum: 4000)),
        (3, GenFacts(widthMaximum: 6000, heightMaximum: 8000)),
        (1, GenFacts(widthMaximum: 20000, heightMaximum: 20000)));

    private static readonly Gen<BackgroundColor> s_genColor = Gen.Select(
        Gen.Byte,
        Gen.Byte,
        Gen.Byte,
        (red, green, blue) => new BackgroundColor(red, green, blue));

    [Fact]
    public void Check_AnyFacts_CompliantExactlyWhenEveryInstagramLimitHolds()
    {
        s_genFacts.Sample(
            facts =>
            {
                ImageCheckResult result = InstagramImagePolicy.Check(facts, s_limits);

                bool expected = IsWithinInstagramLimits(facts);
                return result.IsCompliant == expected && (result.Violations.Count == 0) == expected;
            },
            iter: Iterations);
    }

    [Fact]
    public void OfferChoices_AnyFactsWithAspectRatioOutOfRange_OffersCropPadReplaceUnselected()
    {
        s_genFacts.Where(IsAspectRatioOutOfRange).Sample(
            facts =>
            {
                IReadOnlyList<ImageRemediationChoice> choices = ImageRemediationPolicy.OfferChoices(facts, s_limits);

                ImageRemediationKind[] kinds = [.. choices.Select(choice => choice.Kind)];
                return kinds.SequenceEqual(
                        [ImageRemediationKind.Crop, ImageRemediationKind.Pad, ImageRemediationKind.Replace])
                    && choices.All(choice => !choice.IsSelected);
            },
            iter: Iterations);
    }

    [Fact]
    public void OfferChoices_AnyFactsWithinAspectRatioAndWidth_OffersNoChoices()
    {
        s_genFacts.Where(facts => facts.Width > 0 && facts.Height > 0 && !IsAspectRatioOutOfRange(facts) && facts.Width >= 320)
            .Sample(
                facts => ImageRemediationPolicy.OfferChoices(facts, s_limits).Count == 0,
                iter: Iterations);
    }

    [Fact]
    public void PlanCrop_AnyFactsAndCropBox_PlansCompliantOutputOrNamesViolatedLimit()
    {
        s_genPlanFacts.SelectMany(facts => GenCropBox(facts).Select(box => (facts, box))).Sample(
            sample =>
            {
                (ImageFacts facts, CropBox box) = sample;

                ImageRemediationResult result = ImageRemediationPolicy.PlanCrop(
                    facts,
                    box,
                    s_limits,
                    ImageDecodeLimits.Default);

                return IsCompliantPlanOrNamedRejection(result);
            },
            iter: Iterations);
    }

    [Fact]
    public void PlanPad_AnyFactsAndColor_PlansCompliantOutputOrNamesViolatedLimit()
    {
        s_genPlanFacts.SelectMany(facts => s_genColor.Select(color => (facts, color))).Sample(
            sample =>
            {
                (ImageFacts facts, BackgroundColor color) = sample;

                ImageRemediationResult result = ImageRemediationPolicy.PlanPad(
                    facts,
                    color,
                    s_limits,
                    ImageDecodeLimits.Default);

                return IsCompliantPlanOrNamedRejection(result)
                    && (!result.IsPlanned || result.Plan!.Background == color);
            },
            iter: Iterations);
    }

    private static Gen<ImageFacts> GenFacts(int widthMaximum, int heightMaximum)
    {
        Gen<int> genWidth = Gen.Frequency(
            (3, Gen.OneOfConst(319, 320, 321, 1439, 1440, 1441)),
            (4, Gen.Int[1, widthMaximum]),
            (1, Gen.Int[-2, 0]));

        return genWidth.SelectMany(width => GenHeight(width, heightMaximum)
            .SelectMany(height => Gen.Select(s_genByteSize, s_genFormat, (size, format) => new ImageFacts(width, height, size, format))));
    }

    // Heights are concentrated at the 4:5 and 1.91:1 boundaries so both edges of the aspect range are sampled.
    private static Gen<int> GenHeight(int width, int heightMaximum)
    {
        if (width <= 0)
        {
            return Gen.Int[-1, 10];
        }

        int shortest = (int)(((100L * width) + 190) / 191);
        int tallest = (int)(5L * width / 4);
        return Gen.Frequency(
            (3, Gen.Int[Math.Max(1, shortest), Math.Max(1, tallest)]),
            (3, Gen.OneOfConst(Math.Max(1, shortest - 1), shortest, tallest, tallest + 1)),
            (2, Gen.Int[1, heightMaximum]));
    }

    private static Gen<CropBox> GenCropBox(ImageFacts facts)
    {
        int width = facts.Width;
        int height = facts.Height;
        if (width <= 0 || height <= 0)
        {
            return Gen.Select(Gen.Int[-2, 5], Gen.Int[-2, 5], Gen.Int[-2, 5], Gen.Int[-2, 5], (x, y, w, h) => new CropBox(x, y, w, h));
        }

        Gen<CropBox> inside = Gen.Int[0, width - 1].SelectMany(x => Gen.Int[0, height - 1].SelectMany(y =>
            Gen.Select(Gen.Int[1, width - x], Gen.Int[1, height - y], (w, h) => new CropBox(x, y, w, h))));

        // Boxes whose own ratio sits on the 4:5 or 1.91:1 boundary.
        Gen<CropBox> onBoundary = Gen.Int[1, width].SelectMany(cropWidth => Gen.OneOfConst(
                (int)(5L * cropWidth / 4),
                (int)(5L * cropWidth / 4) + 1,
                (int)(100L * cropWidth / 191),
                (int)(((100L * cropWidth) + 190) / 191))
            .Select(cropHeight => new CropBox(0, 0, cropWidth, Math.Clamp(cropHeight, 1, height))));

        Gen<CropBox> anywhere = Gen.Select(
            Gen.Int[-2, width + 2],
            Gen.Int[-2, height + 2],
            Gen.Int[-2, width + 2],
            Gen.Int[-2, height + 2],
            (x, y, w, h) => new CropBox(x, y, w, h));

        return Gen.Frequency((4, inside), (3, onBoundary), (2, anywhere));
    }

    private static bool IsWithinInstagramLimits(ImageFacts facts) =>
        facts.Format == ImageFileFormat.Jpeg
        && facts.ByteSize >= 0
        && facts.ByteSize <= EightMegabytes
        && facts.Width >= 320
        && facts.Width <= 1440
        && facts.Height > 0
        && 5L * facts.Width >= 4L * facts.Height
        && 100L * facts.Width <= 191L * facts.Height;

    private static bool IsAspectRatioOutOfRange(ImageFacts facts) =>
        facts.Width > 0
        && facts.Height > 0
        && (5L * facts.Width < 4L * facts.Height || 100L * facts.Width > 191L * facts.Height);

    private static bool IsCompliantPlanOrNamedRejection(ImageRemediationResult result)
    {
        if (result.Plan is { } plan)
        {
            var output = new ImageFacts(plan.OutputWidth, plan.OutputHeight, 0, ImageFileFormat.Jpeg);
            return result.Rejection is null
                && plan.RequiresOwnerConfirmation
                && InstagramImagePolicy.Check(output, s_limits).IsCompliant;
        }

        if (result.Rejection is not { } rejection)
        {
            return false;
        }

        // A box outside the image and an image that is already in range name no image limit.
        bool namesNoLimit = rejection.Reason is ImageRemediationRejectionReason.InvalidCropBox
            or ImageRemediationRejectionReason.NotOutOfRange;
        return !string.IsNullOrWhiteSpace(rejection.Message) && (namesNoLimit || rejection.ViolatedLimit is not null);
    }
}
