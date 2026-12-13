namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The publishing switches. Both default to false, so publishing is disabled by default.</summary>
/// <param name="PublishingEnabled">Whether publishing may happen (<c>SocialPublishing:PublishingEnabled</c>).</param>
/// <param name="LiveModeApproved">Whether the Owner approved live mode (<c>SocialPublishing:LiveModeApproved</c>). It never allows publishing by itself.</param>
public readonly record struct PublishingFlags(bool PublishingEnabled = false, bool LiveModeApproved = false);
