using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The result of a purge attempt.</summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="RetentionReasons">The reasons the image was retained; empty unless <paramref name="Outcome"/> is <see cref="PurgeOutcome.Retained"/>.</param>
public sealed record PurgeResult(PurgeOutcome Outcome, IReadOnlyList<PurgeRetentionReason> RetentionReasons)
{
    /// <summary>Gets a value indicating whether the image is now purged.</summary>
    public bool IsPurged => Outcome == PurgeOutcome.Purged;
}
