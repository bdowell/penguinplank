namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Decides whether publishing is switched on. It holds no Meta app mode logic.</summary>
public static class PublishingGatePolicy
{
    /// <summary>The configuration key that enables publishing.</summary>
    public const string PublishingEnabledOption = "SocialPublishing:PublishingEnabled";

    /// <summary>Allows publishing only when <see cref="PublishingFlags.PublishingEnabled"/> is true.</summary>
    /// <param name="flags">The publishing switches.</param>
    /// <returns>Allowed, or a denial that names <see cref="PublishingEnabledOption"/>.</returns>
    public static PublishingGateDecision Evaluate(PublishingFlags flags) =>
        flags.PublishingEnabled
            ? PublishingGateDecision.Allowed
            : PublishingGateDecision.Denied(PublishingEnabledOption);
}
