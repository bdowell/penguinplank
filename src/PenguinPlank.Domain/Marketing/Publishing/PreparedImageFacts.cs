namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The facts about a prepared image that the purge decision needs.</summary>
/// <param name="Id">The prepared image identifier.</param>
/// <param name="PurgedAtUtc">When the image bytes were purged, or <see langword="null"/> when they still exist.</param>
public sealed record PreparedImageFacts(Guid Id, DateTimeOffset? PurgedAtUtc)
{
    /// <summary>Gets a value indicating whether the image bytes were already purged.</summary>
    public bool IsPurged => PurgedAtUtc.HasValue;
}
