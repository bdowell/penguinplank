using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The data for <see cref="IPublishJobStore.RecordReconciledNoMatchAsync"/>: a reconciliation read succeeded and found
/// no matching post. The caller has already run <see cref="RepeatAttemptPolicy"/> and the Requirement 17.4 gate.
/// </summary>
public sealed record ReconciledNoMatchWrite
{
    /// <summary>Creates the write.</summary>
    /// <param name="recordedAtUtc">When the reconciliation result was recorded.</param>
    /// <param name="nextAttemptAtUtc">The earliest time of the repeat attempt, or <see langword="null"/>.</param>
    /// <param name="detail">Free text about the reconciliation. It is redacted here.</param>
    public ReconciledNoMatchWrite(DateTimeOffset recordedAtUtc, DateTimeOffset? nextAttemptAtUtc = null, string? detail = null)
    {
        RecordedAtUtc = recordedAtUtc;
        NextAttemptAtUtc = nextAttemptAtUtc;
        DetailRedacted = detail is null ? null : PublishingRedactor.Redact(detail);
    }

    /// <summary>Gets when the result was recorded.</summary>
    public DateTimeOffset RecordedAtUtc { get; }

    /// <summary>Gets the earliest time of the repeat attempt.</summary>
    public DateTimeOffset? NextAttemptAtUtc { get; }

    /// <summary>Gets the redacted detail text.</summary>
    public string? DetailRedacted { get; }
}
