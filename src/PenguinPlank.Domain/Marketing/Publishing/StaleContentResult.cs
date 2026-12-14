namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The snapshot values the staleness rules read.</summary>
/// <param name="Intent">The Owner-confirmed intent, or <see langword="null"/> when the source is not an event.</param>
/// <param name="AvailabilityCapturedAtUtc">When the availability in the snapshot was captured, or <see langword="null"/> when it carries none.</param>
public sealed record StaleContentInput(PostIntent? Intent, DateTimeOffset? AvailabilityCapturedAtUtc);

/// <summary>The outcome of a staleness check.</summary>
/// <param name="IsStale">True when the content must not be published.</param>
/// <param name="Rule">The first rule that applied, or <see langword="null"/> when fresh.</param>
public sealed record StaleContentResult(bool IsStale, StaleRule? Rule)
{
    /// <summary>The fresh result.</summary>
    public static StaleContentResult Fresh { get; } = new(false, null);

    /// <summary>Builds a stale result.</summary>
    /// <param name="rule">The rule that applied.</param>
    /// <returns>The result.</returns>
    public static StaleContentResult Stale(StaleRule rule) => new(true, rule);
}
