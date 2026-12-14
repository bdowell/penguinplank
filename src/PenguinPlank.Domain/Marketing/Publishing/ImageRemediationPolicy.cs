namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Offers and validates Owner remediation for an out-of-range Instagram image. It never picks crop parameters or a colour,
/// never pre-selects a choice, and never produces an image. The Owner must confirm the final preview afterwards.
/// </summary>
public static class ImageRemediationPolicy
{
    /// <summary>
    /// Lists the remediation choices. An image is out of range when its aspect ratio is outside the limits or its width is
    /// below the minimum. Downscaling a too-wide image and re-encoding are normalization and do not make an image out of range.
    /// </summary>
    /// <param name="facts">The source image metadata.</param>
    /// <param name="limits">The Instagram limits.</param>
    /// <returns>Crop, Pad and Replace with none selected for an out-of-range image; otherwise an empty list.</returns>
    public static IReadOnlyList<ImageRemediationChoice> OfferChoices(ImageFacts facts, InstagramImageLimits limits)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(limits);

        if (!IsOutOfRange(facts, limits))
        {
            return [];
        }

        return
        [
            new ImageRemediationChoice(ImageRemediationKind.Crop),
            new ImageRemediationChoice(ImageRemediationKind.Pad),
            new ImageRemediationChoice(ImageRemediationKind.Replace),
        ];
    }

    /// <summary>Validates an Owner-supplied crop box and plans the output.</summary>
    /// <param name="facts">The source image metadata.</param>
    /// <param name="cropBox">The Owner's crop rectangle in source pixels.</param>
    /// <param name="limits">The Instagram limits.</param>
    /// <param name="decodeLimits">The decode limits for the source.</param>
    /// <returns>A plan whose output satisfies the geometric limits, or a rejection naming the violated limit.</returns>
    public static ImageRemediationResult PlanCrop(
        ImageFacts facts,
        CropBox cropBox,
        InstagramImageLimits limits,
        ImageDecodeLimits decodeLimits)
    {
        ImageRemediationResult? precondition = CheckPreconditions(facts, limits, decodeLimits);
        if (precondition is not null)
        {
            return precondition;
        }

        bool isInside = cropBox.X >= 0
            && cropBox.Y >= 0
            && cropBox.Width > 0
            && cropBox.Height > 0
            && (long)cropBox.X + cropBox.Width <= facts.Width
            && (long)cropBox.Y + cropBox.Height <= facts.Height;
        if (!isInside)
        {
            return Reject(
                ImageRemediationRejectionReason.InvalidCropBox,
                null,
                $"The crop box must be non-empty and lie inside the {facts.Width} x {facts.Height} image.");
        }

        return BuildPlan(ImageRemediationKind.Crop, cropBox, cropBox.Width, cropBox.Height, 0, 0, null, limits);
    }

    /// <summary>
    /// Plans padding with the Owner's colour. The canvas is the smallest centred enlargement that brings the aspect ratio
    /// to the nearest limit; the Owner supplies only the colour.
    /// </summary>
    /// <param name="facts">The source image metadata.</param>
    /// <param name="background">The Owner-selected background colour.</param>
    /// <param name="limits">The Instagram limits.</param>
    /// <param name="decodeLimits">The decode limits for the source.</param>
    /// <returns>A plan whose output satisfies the geometric limits, or a rejection naming the violated limit.</returns>
    public static ImageRemediationResult PlanPad(
        ImageFacts facts,
        BackgroundColor background,
        InstagramImageLimits limits,
        ImageDecodeLimits decodeLimits)
    {
        ImageRemediationResult? precondition = CheckPreconditions(facts, limits, decodeLimits);
        if (precondition is not null)
        {
            return precondition;
        }

        int canvasWidth = facts.Width;
        int canvasHeight = facts.Height;
        AspectRatio min = limits.MinimumAspectRatio;
        AspectRatio max = limits.MaximumAspectRatio;
        if (max.CompareDimensions(facts.Width, facts.Height) > 0)
        {
            // Too wide: raise the height so width:height equals the maximum (ceiling division).
            canvasHeight = checked((int)CeilingDivide((long)facts.Width * max.Denominator, max.Numerator));
        }
        else if (min.CompareDimensions(facts.Width, facts.Height) < 0)
        {
            // Too tall: raise the width so width:height equals the minimum (ceiling division).
            canvasWidth = checked((int)CeilingDivide((long)facts.Height * min.Numerator, min.Denominator));
        }

        int offsetX = (canvasWidth - facts.Width) / 2;
        int offsetY = (canvasHeight - facts.Height) / 2;
        var region = new CropBox(0, 0, facts.Width, facts.Height);
        return BuildPlan(ImageRemediationKind.Pad, region, canvasWidth, canvasHeight, offsetX, offsetY, background, limits);
    }

    private static bool IsOutOfRange(ImageFacts facts, InstagramImageLimits limits)
    {
        if (!ImageLimitChecks.HasValidDimensions(facts))
        {
            return false;
        }

        return facts.Width < limits.MinimumWidth
            || limits.MinimumAspectRatio.CompareDimensions(facts.Width, facts.Height) < 0
            || limits.MaximumAspectRatio.CompareDimensions(facts.Width, facts.Height) > 0;
    }

    private static ImageRemediationResult? CheckPreconditions(
        ImageFacts facts,
        InstagramImageLimits limits,
        ImageDecodeLimits decodeLimits)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(decodeLimits);

        if (!ImageLimitChecks.HasValidDimensions(facts))
        {
            return Reject(
                ImageRemediationRejectionReason.InvalidMetadata,
                ImageLimit.InvalidMetadata,
                ImageLimitChecks.InvalidMetadata(facts).Message);
        }

        IReadOnlyList<ImageViolation> decodeViolations = ImageDecodeLimitPolicy.Check(facts, decodeLimits);
        if (decodeViolations.Count > 0)
        {
            return Reject(
                ImageRemediationRejectionReason.DecodeLimitExceeded,
                decodeViolations[0].Limit,
                decodeViolations[0].Message);
        }

        if (!IsOutOfRange(facts, limits))
        {
            return Reject(
                ImageRemediationRejectionReason.NotOutOfRange,
                null,
                "The image is within the limits, so no crop or padding is offered.");
        }

        return null;
    }

    private static ImageRemediationResult BuildPlan(
        ImageRemediationKind kind,
        CropBox region,
        int canvasWidth,
        int canvasHeight,
        int offsetX,
        int offsetY,
        BackgroundColor? background,
        InstagramImageLimits limits)
    {
        // Aspect-preserving downscale to the maximum width is normalization, not a composition change.
        int outputWidth = canvasWidth > limits.MaximumWidth ? limits.MaximumWidth : canvasWidth;
        int outputHeight = outputWidth == canvasWidth
            ? canvasHeight
            : checked((int)RoundedScale(canvasHeight, outputWidth, canvasWidth));

        var violations = new List<ImageViolation>();
        ImageLimitChecks.CheckWidth(outputWidth, limits.MinimumWidth, limits.MaximumWidth, violations);
        if (outputHeight < 1)
        {
            violations.Add(ImageLimitChecks.InvalidMetadata(new ImageFacts(outputWidth, outputHeight, 0, ImageFileFormat.Jpeg)));
        }
        else
        {
            ImageLimitChecks.CheckAspectRatio(
                outputWidth,
                outputHeight,
                limits.MinimumAspectRatio,
                limits.MaximumAspectRatio,
                violations);
        }

        if (violations.Count > 0)
        {
            return Reject(ImageRemediationRejectionReason.LimitViolated, violations[0].Limit, violations[0].Message);
        }

        return ImageRemediationResult.FromPlan(new TransformPlan(
            kind,
            region,
            canvasWidth,
            canvasHeight,
            offsetX,
            offsetY,
            background,
            outputWidth,
            outputHeight));
    }

    private static long CeilingDivide(long numerator, long denominator) => (numerator + denominator - 1) / denominator;

    private static long RoundedScale(long value, long numerator, long denominator) =>
        ((value * numerator) + (denominator / 2)) / denominator;

    private static ImageRemediationResult Reject(ImageRemediationRejectionReason reason, ImageLimit? limit, string message) =>
        ImageRemediationResult.FromRejection(new ImageRemediationRejection(reason, limit, message));
}
