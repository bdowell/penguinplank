using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 13: Image limits and remediation choices**
/// <para>
/// For any image facts, <see cref="InstagramImagePolicy.Check"/> reports no violation if and only if the format is
/// standard JPEG, the size is at most 8 MB, the width is 320 to 1440 and the aspect ratio is 4:5 to 1.91:1. For any image
/// facts that are out of range, <see cref="ImageRemediationPolicy.OfferChoices"/> returns Replace last, with none marked
/// selected and produces no output image, and offers Crop and Pad exactly when each can succeed (neither enlarges, so an
/// image below the minimum width whose ratio is in range gets Replace only). For any valid-metadata image at least 320
/// pixels wide within the decode limits whose only fault is the aspect ratio, <see cref="ImageRemediationPolicy.PlanPad"/>
/// succeeds with output that satisfies <see cref="InstagramImagePolicy.Check"/>; for any in-range crop box inside an
/// out-of-range image, <see cref="ImageRemediationPolicy.PlanCrop"/> succeeds. For arbitrary crop boxes and colours the
/// plan is compliant or the rejection names a violated limit, and the plans that must succeed do succeed.
/// </para>
/// Validates: Requirements 10.1, 10.2, 10.3, 10.4, 10.10, 10.13
/// </summary>
public sealed class ImageLimitsAndRemediationChoicesPropertyTests
{
    private const int Iterations = 1000;
    private const long EightMegabytes = 8_000_000;
    private const int MaximumDecodeDimension = 16_384;
    private const long MaximumDecodePixels = 40_000_000;
    private static readonly InstagramImageLimits s_limits = InstagramImageLimits.G1Defaults;

    private static readonly int[] s_widthBoundaries = [319, 320, 321, 1439, 1440, 1441];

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

    // Valid metadata, at least 320 wide, within the decode limits, and out of range only because of the aspect ratio.
    // Built directly from feasible height ranges per width, so no sample is ever rejected.
    private static readonly Gen<ImageFacts> s_genAspectOnlyFacts = GenAspectOnlyFacts(minimumWideHeight: 1);

    // As above, and also wide enough that a box with a 320 pixel width fits inside the image.
    private static readonly Gen<(ImageFacts Facts, CropBox Box)> s_genCropSuccess = GenAspectOnlyFacts(minimumWideHeight: 168)
        .SelectMany(facts => GenInRangeBox(facts).Select(box => (facts, box)));

    // Any width of at least one pixel; the aspect ratio is chosen by construction.
    private static readonly Gen<ImageFacts> s_genOutOfRangeFacts = Gen.Frequency(
        (1, GenAspectOutFacts(widthMaximum: 2000, heightMaximum: 4000)),
        (1, GenBelowMinimumWidthInRangeFacts()));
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
    public void OfferChoices_AnyOutOfRangeFacts_OffersReplaceLastAndExactlyTheChoicesThatCanSucceed()
    {
        s_genOutOfRangeFacts.Sample(

            facts =>
            {
                IReadOnlyList<ImageRemediationChoice> choices = ImageRemediationPolicy.OfferChoices(facts, s_limits);
                ImageRemediationKind[] kinds = [.. choices.Select(choice => choice.Kind)];
                bool padSucceeds = ImageRemediationPolicy.PlanPad(
                    facts,
                    new BackgroundColor(0, 0, 0),
                    s_limits,
                    ImageDecodeLimits.Default).IsPlanned;
                return kinds.Last() == ImageRemediationKind.Replace
                    && kinds.Count(kind => kind == ImageRemediationKind.Replace) == 1
                    && choices.All(choice => !choice.IsSelected)
                    && kinds.Contains(ImageRemediationKind.Pad) == padSucceeds
                    && kinds.Contains(ImageRemediationKind.Crop) == (WidestInRangeCropWidth(facts) >= 320)
                    && kinds.SequenceEqual(kinds.Order());
            },
            iter: Iterations);
    }

    [Fact]
    public void OfferChoices_AnyFactsBelowMinimumWidthWithRatioInRange_OffersOnlyReplace()
    {
        GenBelowMinimumWidthInRangeFacts().Sample(

            facts => ImageRemediationPolicy.OfferChoices(facts, s_limits).Select(choice => choice.Kind)
                .SequenceEqual([ImageRemediationKind.Replace]),
            iter: Iterations);
    }

    [Fact]
    public void OfferChoices_AnyFactsWithinAspectRatioAndWidth_OffersNoChoices()
    {
        GenWithinRangeFacts().Sample(
            facts => ImageRemediationPolicy.OfferChoices(facts, s_limits).Count == 0,
            iter: Iterations);
    }

    [Fact]
    public void PlanPad_AnyDecodableImageAtLeastMinimumWidthWhoseOnlyFaultIsAspectRatio_SucceedsWithCompliantOutput()
    {
        s_genAspectOnlyFacts.SelectMany(facts => s_genColor.Select(color => (facts, color))).Sample(
            sample =>
            {
                (ImageFacts facts, BackgroundColor color) = sample;
                ImageRemediationResult result = ImageRemediationPolicy.PlanPad(
                    facts,
                    color,
                    s_limits,
                    ImageDecodeLimits.Default);
                if (result.Plan is not { } plan)
                {
                    return false;
                }

                var output = new ImageFacts(plan.OutputWidth, plan.OutputHeight, facts.ByteSize, ImageFileFormat.Jpeg);
                return plan.Background == color
                    && plan.RequiresOwnerConfirmation
                    && InstagramImagePolicy.Check(output, s_limits).IsCompliant;
            },
            iter: Iterations);
    }

    [Fact]
    public void PlanCrop_AnyInRangeBoxInsideAnOutOfRangeImage_SucceedsWithCompliantOutput()
    {
        s_genCropSuccess.Sample(
            sample =>
            {
                (ImageFacts facts, CropBox box) = sample;
                ImageRemediationResult result = ImageRemediationPolicy.PlanCrop(
                    facts,
                    box,
                    s_limits,
                    ImageDecodeLimits.Default);
                return result.Plan is { } plan
                    && plan.SourceRegion == box
                    && (plan.OutputWidth, plan.OutputHeight) == (box.Width, box.Height)
                    && InstagramImagePolicy.Check(
                        new ImageFacts(plan.OutputWidth, plan.OutputHeight, 0, ImageFileFormat.Jpeg),
                        s_limits).IsCompliant;
            },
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

                // An always-rejecting implementation must fail: a plan is required whenever one is possible.
                if (MustPlanCrop(facts, box))
                {
                    return result.IsPlanned && IsCompliantPlanOrNamedRejection(result);
                }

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
                bool mustPlan = IsAspectRatioOutOfRange(facts) && facts.Width >= 320 && IsWithinDecodeLimits(facts);
                return IsCompliantPlanOrNamedRejection(result)
                    && (!result.IsPlanned || result.Plan!.Background == color)
                    && (!mustPlan || result.IsPlanned);
            },
            iter: Iterations);
    }

    private static Gen<ImageFacts> GenAspectOnlyFacts(int minimumWideHeight)
    {
        Gen<int> genWidth = Gen.Frequency(
            (1, Gen.OneOfConst(320, 321, 1439, 1440, 1441)),
            (4, Gen.Int[320, 3000]),
            (1, Gen.Int[3000, MaximumDecodeDimension]));

        return genWidth.SelectMany(width =>
        {
            long pixelCeiling = Math.Min(MaximumDecodeDimension, MaximumDecodePixels / width);
            var heightGens = new List<Gen<int>>();
            int wideMaximum = (int)Math.Min((100L * width) - 1, 191L * pixelCeiling) / 191;
            if (wideMaximum >= minimumWideHeight)
            {
                heightGens.Add(GenIntInclusive(minimumWideHeight, wideMaximum));
            }

            int tallMinimum = (int)(5L * width / 4) + 1;
            if (tallMinimum <= pixelCeiling)
            {
                heightGens.Add(GenIntInclusive(tallMinimum, (int)pixelCeiling));
            }

            if (heightGens.Count == 0)
            {
                throw new InvalidOperationException($"No aspect-only height exists for width {width}.");
            }

            return Gen.OneOf([.. heightGens]).Select(height => new ImageFacts(width, height, 1_000_000, ImageFileFormat.Jpeg));
        });
    }

    private static Gen<ImageFacts> GenBelowMinimumWidthInRangeFacts() =>
        GenWidth(1, 319).SelectMany(width => GenInRangeHeight(width).SelectMany(height => GenMetadata(width, height)));

    private static Gen<ImageFacts> GenWithinRangeFacts() =>
        GenWidth(320, 2000).SelectMany(width => GenInRangeHeight(width).SelectMany(height => GenMetadata(width, height)));

    private static Gen<ImageFacts> GenAspectOutFacts(int widthMaximum, int heightMaximum) =>
        GenWidth(1, widthMaximum).SelectMany(width =>
        {
            var heightGens = new List<Gen<int>>();
            int wideMaximum = (int)(((100L * width) - 1) / 191);
            if (wideMaximum >= 1)
            {
                heightGens.Add(GenIntInclusive(1, wideMaximum));
            }

            int tallMinimum = (int)(5L * width / 4) + 1;
            heightGens.Add(GenIntInclusive(tallMinimum, Math.Max(tallMinimum, heightMaximum)));
            return Gen.OneOf([.. heightGens]).SelectMany(height => GenMetadata(width, height));
        });

    // Heights whose ratio is 4:5 to 1.91:1 for the width; this range is never empty because a square is in range.
    private static Gen<int> GenInRangeHeight(int width) =>
        GenIntInclusive((int)(((100L * width) + 190) / 191), (int)(5L * width / 4));

    private static Gen<int> GenWidth(int minimum, int maximum)
    {
        int[] boundaries = [.. s_widthBoundaries.Where(value => value >= minimum && value <= maximum)];
        Gen<int> range = GenIntInclusive(minimum, maximum);
        return boundaries.Length == 0
            ? range
            : Gen.Frequency((3, Gen.OneOfConst(boundaries)), (5, range));
    }

    // Both ends of the range are sampled often because the policy boundaries sit there.
    private static Gen<int> GenIntInclusive(int minimum, int maximum) =>
        minimum == maximum
            ? Gen.Const(minimum)
            : Gen.Frequency((1, Gen.OneOfConst(minimum, maximum)), (4, Gen.Int[minimum, maximum]));

    private static Gen<ImageFacts> GenMetadata(int width, int height) =>
        Gen.Select(s_genByteSize, s_genFormat, (size, format) => new ImageFacts(width, height, size, format));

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

    // A box inside the image whose own ratio is within 4:5 to 1.91:1 and whose width is 320 to 1440 (no downscale).
    private static Gen<CropBox> GenInRangeBox(ImageFacts facts)
    {
        int widest = (int)Math.Min(WidestInRangeCropWidth(facts), 1440);
        return Gen.Int[320, widest].SelectMany(cropWidth =>
        {
            int shortestHeight = (int)(((100L * cropWidth) + 190) / 191);
            int tallestHeight = (int)Math.Min(facts.Height, 5L * cropWidth / 4);
            return Gen.Frequency(
                    (1, Gen.OneOfConst(shortestHeight, tallestHeight)),
                    (3, Gen.Int[shortestHeight, tallestHeight]))
                .SelectMany(cropHeight => Gen.Select(
                    Gen.Int[0, facts.Width - cropWidth],
                    Gen.Int[0, facts.Height - cropHeight],
                    (x, y) => new CropBox(x, y, cropWidth, cropHeight)));
        });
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

    private static bool IsWithinDecodeLimits(ImageFacts facts) =>
        facts.Width is > 0 and <= MaximumDecodeDimension
        && facts.Height is > 0 and <= MaximumDecodeDimension
        && (long)facts.Width * facts.Height <= MaximumDecodePixels;

    // A crop never enlarges, so its width is at most the image width, and for a too-wide image at most 1.91 times the height.
    private static long WidestInRangeCropWidth(ImageFacts facts) =>
        100L * facts.Width > 191L * facts.Height ? 191L * facts.Height / 100 : facts.Width;

    private static bool MustPlanCrop(ImageFacts facts, CropBox box) =>
        (IsAspectRatioOutOfRange(facts) || facts.Width < 320)
        && facts.Width > 0
        && facts.Height > 0
        && IsWithinDecodeLimits(facts)
        && box.X >= 0
        && box.Y >= 0
        && box.Width is >= 320 and <= 1440
        && box.Height > 0
        && (long)box.X + box.Width <= facts.Width
        && (long)box.Y + box.Height <= facts.Height
        && 5L * box.Width >= 4L * box.Height
        && 100L * box.Width <= 191L * box.Height;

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
