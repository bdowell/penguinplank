namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Enforces that an attempt history belongs to exactly one publish job and one destination. The retry, repeat and
/// reconciliation policies call this first and fail closed: a history that mixes jobs, platforms or destinations could
/// let one job's refusals, uncertainty or spent repeat change another job's decision, so it is rejected instead of
/// being filtered.
/// </summary>
public static class AttemptHistoryScope
{
    /// <summary>Validates that every attempt belongs to the same job and destination and to <paramref name="platform"/>.</summary>
    /// <param name="platform">The platform the history is for.</param>
    /// <param name="attempts">The attempts to validate; it may be empty.</param>
    /// <exception cref="ArgumentNullException"><paramref name="attempts"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// An element is <see langword="null"/>, an attempt belongs to a different platform than <paramref name="platform"/>,
    /// or the attempts mix <see cref="PublishAttemptRecord.JobId"/> values or <see cref="PublishAttemptRecord.Destination"/> values.
    /// </exception>
    public static void EnsureSingleScope(PublishingPlatform platform, IReadOnlyList<PublishAttemptRecord> attempts)
    {
        ArgumentNullException.ThrowIfNull(attempts);

        PublishAttemptRecord? first = null;
        foreach (PublishAttemptRecord? attempt in attempts)
        {
            if (attempt is null)
            {
                throw new ArgumentException("The attempt history must not contain a null attempt.", nameof(attempts));
            }

            if (attempt.Platform != platform)
            {
                throw new ArgumentException("The attempt history must contain only attempts of the decided platform.", nameof(attempts));
            }

            first ??= attempt;
            if (attempt.JobId != first.JobId)
            {
                throw new ArgumentException("The attempt history must belong to one publish job.", nameof(attempts));
            }

            if (!string.Equals(attempt.Destination, first.Destination, StringComparison.Ordinal))
            {
                throw new ArgumentException("The attempt history must belong to one destination.", nameof(attempts));
            }
        }
    }
}
