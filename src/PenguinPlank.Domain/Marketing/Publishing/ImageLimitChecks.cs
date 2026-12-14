namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Shared limit checks. Every limit is nullable so unverified limits are skipped.</summary>
internal static class ImageLimitChecks
{
    internal static bool HasValidDimensions(ImageFacts facts) => facts.Width > 0 && facts.Height > 0;

    internal static ImageViolation InvalidMetadata(ImageFacts facts) =>
        new(ImageLimit.InvalidMetadata, $"Image metadata is not usable (width {facts.Width}, height {facts.Height}, size {facts.ByteSize}).");

    internal static void CheckByteSize(ImageFacts facts, long? maximumBytes, List<ImageViolation> violations)
    {
        if (facts.ByteSize < 0)
        {
            violations.Add(InvalidMetadata(facts));
            return;
        }

        if (maximumBytes is { } maximum && facts.ByteSize > maximum)
        {
            violations.Add(new ImageViolation(
                ImageLimit.ByteSize,
                $"Image is {facts.ByteSize} bytes; at most {maximum} bytes are allowed."));
        }
    }

    internal static void CheckWidth(int width, int? minimumWidth, int? maximumWidth, List<ImageViolation> violations)
    {
        if (minimumWidth is { } minimum && width < minimum)
        {
            violations.Add(new ImageViolation(ImageLimit.MinimumWidth, $"Image is {width} pixels wide; at least {minimum} are required."));
        }

        if (maximumWidth is { } maximum && width > maximum)
        {
            violations.Add(new ImageViolation(ImageLimit.MaximumWidth, $"Image is {width} pixels wide; at most {maximum} are allowed."));
        }
    }

    internal static void CheckAspectRatio(
        int width,
        int height,
        AspectRatio? minimum,
        AspectRatio? maximum,
        List<ImageViolation> violations)
    {
        if (minimum is { } min && min.CompareDimensions(width, height) < 0)
        {
            violations.Add(new ImageViolation(
                ImageLimit.MinimumAspectRatio,
                $"Image is {width} x {height}, which is taller than the {min.Numerator}:{min.Denominator} limit."));
        }

        if (maximum is { } max && max.CompareDimensions(width, height) > 0)
        {
            violations.Add(new ImageViolation(
                ImageLimit.MaximumAspectRatio,
                $"Image is {width} x {height}, which is wider than the {max.Numerator}:{max.Denominator} limit."));
        }
    }
}
