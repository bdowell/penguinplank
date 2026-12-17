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
    /// <remarks>
    /// Neither crop nor padding enlarges the pixels that carry the picture, so an image below the minimum width whose aspect
    /// ratio is within range (for example 300 x 250) can only be replaced, and only Replace is offered. In general a choice is
    /// offered only when it can succeed: Crop when some in-range crop at least the minimum width fits inside the image, Pad
    /// when the padded canvas meets the limits. Replace is always offered for an out-of-range image. The decode limits are
    /// not considered here; <see cref="PlanCrop"/> and <see cref="PlanPad"/> still check them.
    /// </remarks>
    /// <param name="facts">The source image metadata.</param>
    /// <param name="limits">The Instagram limits.</param>
    /// <returns>
    /// For an out-of-range image, the choices that can succeed (Crop, Pad) followed by Replace, none selected; otherwise an
    /// empty list.
    /// </returns>
    public static IReadOnlyList<ImageRemediationChoice> OfferChoices(ImageFacts facts, InstagramImageLimits limits)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(limits);
        if (!IsOutOfRange(facts, limits))
        {
            return [];
        }

        List<ImageRemediationChoice> choices = [];
        if (CanCropSucceed(facts, limits))
        {
            choices.Add(new ImageRemediationChoice(ImageRemediationKind.Crop));
        }

        if (CanPadSucceed(facts, limits))
        {
            choices.Add(new ImageRemediationChoice(ImageRemediationKind.Pad));
        }

        choices.Add(new ImageRemediationChoice(ImageRemediationKind.Replace));
        return choices;
    }

    /// <summary>Validates an Owner-supplied crop box and plans the output.</summary>
    /// <remarks>
    /// The returned plan is a proposal. It takes effect only after the Owner confirms the preview.
    /// </remarks>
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
    /// Proposes padding with the Owner's colour. The canvas is the smallest centred enlargement that brings the aspect ratio
    /// to the nearest limit.
    /// </summary>
    /// <remarks>
    /// The plan is a PROPOSAL that requires Owner confirmation of the preview: the policy computes the canvas size and the
    /// centred offset itself, and the Owner may change the colour only. Nothing is applied until the Owner confirms.
    /// </remarks>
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

        (int canvasWidth, int canvasHeight) = CalculatePadCanvas(facts, limits);
        int offsetX = (canvasWidth - facts.Width) / 2;
        int offsetY = (canvasHeight - facts.Height) / 2;
        var region = new CropBox(0, 0, facts.Width, facts.Height);
        return BuildPlan(ImageRemediationKind.Pad, region, canvasWidth, canvasHeight, offsetX, offsetY, background, limits);
    }

    private static (int Width, int Height) CalculatePadCanvas(ImageFacts facts, InstagramImageLimits limits)
    {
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

        return (canvasWidth, canvasHeight);
    }

    private static bool CanPadSucceed(ImageFacts facts, InstagramImageLimits limits)
    {
        try
        {
            (int canvasWidth, int canvasHeight) = CalculatePadCanvas(facts, limits);
            return CheckOutput(canvasWidth, canvasHeight, limits, out _, out _).Count == 0;
        }
        catch (OverflowException)
        {
            // A canvas that does not fit in an int cannot be a valid output.
            return false;
        }
    }

    // A crop never enlarges, so it can only succeed when the widest in-range crop reaches the minimum width. For a too-wide
    // image that crop is limited by the height: at most Height * Numerator / Denominator pixels wide at the maximum ratio.
    // For a too-tall or already in-range-ratio image it is the full width.
    private static bool CanCropSucceed(ImageFacts facts, InstagramImageLimits limits)
    {
        long widestCrop = facts.Width;
        AspectRatio max = limits.MaximumAspectRatio;
        if (max.CompareDimensions(facts.Width, facts.Height) > 0)
        {
            widestCrop = (long)facts.Height * max.Numerator / max.Denominator;
        }

        return widestCrop >= limits.MinimumWidth;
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
        List<ImageViolation> violations = CheckOutput(canvasWidth, canvasHeight, limits, out int outputWidth, out int outputHeight);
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

    private static List<ImageViolation> CheckOutput(
        int canvasWidth,
        int canvasHeight,
        InstagramImageLimits limits,
        out int outputWidth,
        out int outputHeight)
    {
        // Aspect-preserving downscale to the maximum width is normalization, not a composition change.
        outputWidth = canvasWidth > limits.MaximumWidth ? limits.MaximumWidth : canvasWidth;
        outputHeight = outputWidth == canvasWidth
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

        return violations;
    }

    private static long CeilingDivide(long numerator, long denominator) => (numerator + denominator - 1) / denominator;

    private static long RoundedScale(long value, long numerator, long denominator) =>
        ((value * numerator) + (denominator / 2)) / denominator;

    private static ImageRemediationResult Reject(ImageRemediationRejectionReason reason, ImageLimit? limit, string message) =>
        ImageRemediationResult.FromRejection(new ImageRemediationRejection(reason, limit, message));
}
