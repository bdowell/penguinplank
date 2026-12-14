namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The two independent, bounded automatic-retry budgets of one job and destination. The preparation budget bounds
/// attempts that failed before a publish call was sent; the publication budget bounds sent publish calls that were
/// confirmed refused. Neither budget includes or restores the single automatic repeat after a confirmed no-match
/// reconciliation (<see cref="RepeatAttemptPolicy"/>).
/// </summary>
public readonly record struct RetryLimits
{
    /// <summary>Initializes a new instance of the <see cref="RetryLimits"/> struct.</summary>
    /// <param name="maxPreparationAttempts">The preparation attempt maximum, at least 1.</param>
    /// <param name="maxPublicationAttempts">The publication attempt maximum, at least 1.</param>
    /// <exception cref="ArgumentOutOfRangeException">A maximum is less than 1.</exception>
    public RetryLimits(int maxPreparationAttempts, int maxPublicationAttempts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPreparationAttempts, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPublicationAttempts, 1);
        MaxPreparationAttempts = maxPreparationAttempts;
        MaxPublicationAttempts = maxPublicationAttempts;
    }

    /// <summary>Gets the maximum number of preparation (pre-send) attempts, at least 1 (Requirement 17.10: default 3, range 1 to 10).</summary>
    public int MaxPreparationAttempts { get; }

    /// <summary>Gets the maximum number of publication attempts before the automatic repeat is authorised, at least 1; 1 means a refused publish call is never retried in place.</summary>
    public int MaxPublicationAttempts { get; }
}
