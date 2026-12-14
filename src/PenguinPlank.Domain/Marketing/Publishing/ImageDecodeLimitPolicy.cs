namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Decides from header metadata alone whether an image is safe to decode.</summary>
public static class ImageDecodeLimitPolicy
{
    /// <summary>Checks the pixel dimensions, pixel count and decoded memory of an image against the decode limits.</summary>
    /// <param name="facts">The image header metadata.</param>
    /// <param name="limits">The decode limits.</param>
    /// <returns>The violated decode limits. Empty when decoding is allowed.</returns>
    public static IReadOnlyList<ImageViolation> Check(ImageFacts facts, ImageDecodeLimits limits)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(limits);

        var violations = new List<ImageViolation>();
        if (!ImageLimitChecks.HasValidDimensions(facts))
        {
            violations.Add(ImageLimitChecks.InvalidMetadata(facts));
            return violations;
        }

        if (facts.Width > limits.MaximumDimension || facts.Height > limits.MaximumDimension)
        {
            violations.Add(new ImageViolation(
                ImageLimit.DecodeDimension,
                $"Image is {facts.Width} x {facts.Height} pixels; a side may be at most {limits.MaximumDimension} pixels."));
        }

        long pixels = (long)facts.Width * facts.Height;
        if (pixels > limits.MaximumPixelCount)
        {
            violations.Add(new ImageViolation(
                ImageLimit.DecodePixelCount,
                $"Image has {pixels} pixels; at most {limits.MaximumPixelCount} are allowed."));
        }

        // pixels * BytesPerPixel > MaximumDecodedBytes, rearranged so it cannot overflow.
        if (limits.BytesPerPixel > 0 && pixels > limits.MaximumDecodedBytes / limits.BytesPerPixel)
        {
            violations.Add(new ImageViolation(
                ImageLimit.DecodedBytes,
                $"Decoding the image needs more than {limits.MaximumDecodedBytes} bytes of memory."));
        }

        return violations;
    }
}
