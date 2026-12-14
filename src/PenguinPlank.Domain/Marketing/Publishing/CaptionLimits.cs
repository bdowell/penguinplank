namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The longest caption each platform accepts, in Unicode characters (code points).</summary>
/// <remarks>The defaults are the published platform limits; callers may pass other values.</remarks>
/// <param name="FacebookMaximumLength">The longest Facebook caption.</param>
/// <param name="InstagramMaximumLength">The longest Instagram caption.</param>
public sealed record CaptionLimits(
    int FacebookMaximumLength = CaptionLimits.DefaultFacebookMaximumLength,
    int InstagramMaximumLength = CaptionLimits.DefaultInstagramMaximumLength)
{
    /// <summary>The default Facebook maximum.</summary>
    public const int DefaultFacebookMaximumLength = 63_206;

    /// <summary>The default Instagram maximum.</summary>
    public const int DefaultInstagramMaximumLength = 2_200;

    /// <summary>Returns the maximum for a platform.</summary>
    /// <param name="platform">The platform.</param>
    /// <returns>The maximum caption length.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The platform is unknown.</exception>
    public int For(PublishingPlatform platform)
    {
        return platform switch
        {
            PublishingPlatform.Facebook => FacebookMaximumLength,
            PublishingPlatform.Instagram => InstagramMaximumLength,
            _ => throw new ArgumentOutOfRangeException(nameof(platform)),
        };
    }
}
