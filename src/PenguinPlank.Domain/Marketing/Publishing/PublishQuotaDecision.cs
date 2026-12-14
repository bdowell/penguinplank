namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The outcome of a publishing quota evaluation.</summary>
/// <param name="Outcome">The result category.</param>
/// <param name="Remaining">The publishes left. Zero unless the outcome is Available.</param>
/// <param name="ResetsAtUtc">When the quota window resets. Set only when the outcome is Exhausted.</param>
public sealed record PublishQuotaDecision(PublishQuotaOutcome Outcome, int Remaining, DateTimeOffset? ResetsAtUtc)
{
    /// <summary>Gets a value indicating whether a container may be created.</summary>
    public bool IsAvailable => Outcome == PublishQuotaOutcome.Available;

    /// <summary>Creates an Available decision.</summary>
    /// <param name="remaining">The publishes left. Must be positive.</param>
    /// <returns>The decision.</returns>
    public static PublishQuotaDecision Available(int remaining) => new(PublishQuotaOutcome.Available, remaining, null);

    /// <summary>Creates an Exhausted decision.</summary>
    /// <param name="resetsAtUtc">When the quota window resets.</param>
    /// <returns>The decision.</returns>
    public static PublishQuotaDecision Exhausted(DateTimeOffset resetsAtUtc) => new(PublishQuotaOutcome.Exhausted, 0, resetsAtUtc);

    /// <summary>Creates the fail-closed decision for an unusable reading.</summary>
    /// <returns>The decision.</returns>
    public static PublishQuotaDecision Unreadable() => new(PublishQuotaOutcome.Unreadable, 0, null);
}
