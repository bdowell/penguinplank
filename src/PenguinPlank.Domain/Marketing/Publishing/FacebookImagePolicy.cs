namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Checks an image against the configured Facebook limits. Unverified limits are reported, never assumed.</summary>
public static class FacebookImagePolicy
{
    /// <summary>Evaluates only the limits that are set. Each null limit is listed as unverified.</summary>
    /// <param name="facts">The image metadata.</param>
    /// <param name="limits">The configured Facebook limits.</param>
    /// <returns>The violations of verified limits and the list of unverified limits.</returns>
    public static ImageCheckResult Check(ImageFacts facts, FacebookImageLimits limits)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(limits);

        var violations = new List<ImageViolation>();
        var unverified = new List<ImageLimit>();

        if (limits.AcceptedFormats is { } formats)
        {
            if (!formats.Contains(facts.Format))
            {
                violations.Add(new ImageViolation(ImageLimit.Format, $"Image format {facts.Format} is not accepted for Facebook."));
            }
        }
        else
        {
            unverified.Add(ImageLimit.Format);
        }

        if (limits.MaximumBytes is null)
        {
            unverified.Add(ImageLimit.ByteSize);
        }

        ImageLimitChecks.CheckByteSize(facts, limits.MaximumBytes, violations);

        if (limits.MinimumWidth is null)
        {
            unverified.Add(ImageLimit.MinimumWidth);
        }

        if (limits.MaximumWidth is null)
        {
            unverified.Add(ImageLimit.MaximumWidth);
        }

        if (limits.MinimumAspectRatio is null)
        {
            unverified.Add(ImageLimit.MinimumAspectRatio);
        }

        if (limits.MaximumAspectRatio is null)
        {
            unverified.Add(ImageLimit.MaximumAspectRatio);
        }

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

        return new ImageCheckResult(violations, unverified);
    }
}
