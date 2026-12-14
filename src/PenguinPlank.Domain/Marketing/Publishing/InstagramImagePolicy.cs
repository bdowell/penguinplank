namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Checks an image against the Instagram limits.</summary>
public static class InstagramImagePolicy
{
    /// <summary>Checks format (standard JPEG, not MPO or JPS), size, width and aspect ratio. All bounds are inclusive.</summary>
    /// <param name="facts">The image metadata.</param>
    /// <param name="limits">The Instagram limits.</param>
    /// <returns>The result listing every violated limit.</returns>
    public static ImageCheckResult Check(ImageFacts facts, InstagramImageLimits limits)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(limits);

        var violations = new List<ImageViolation>();
        if (facts.Format != ImageFileFormat.Jpeg)
        {
            violations.Add(new ImageViolation(
                ImageLimit.Format,
                $"Image format is {facts.Format}; Instagram requires a standard JPEG (not MPO or JPS)."));
        }

        ImageLimitChecks.CheckByteSize(facts, limits.MaximumBytes, violations);
        if (ImageLimitChecks.HasValidDimensions(facts))
        {
            ImageLimitChecks.CheckWidth(facts.Width, limits.MinimumWidth, limits.MaximumWidth, violations);
            ImageLimitChecks.CheckAspectRatio(
                facts.Width,
                facts.Height,
                limits.MinimumAspectRatio,
                limits.MaximumAspectRatio,
                violations);
        }
        else
        {
            violations.Add(ImageLimitChecks.InvalidMetadata(facts));
        }

        return new ImageCheckResult(violations, []);
    }
}
