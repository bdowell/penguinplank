namespace PenguinPlank.Application.Integrations.Worker;

/// <summary>Timing and sizing settings for the Background_Worker.</summary>
/// <param name="PollInterval">The wait between processing cycles. Must be positive.</param>
/// <param name="LeaseDuration">
/// How long a lease lasts before another worker may reclaim the item. Must be positive. The
/// worker renews the lease to a full duration before each item, so this is the time a single item
/// has, not the time for the whole batch.
/// </param>
/// <param name="BatchSize">The largest number of items leased per cycle. Must be positive.</param>
/// <param name="DispatchTimeout">
/// The longest one item may take to dispatch before it is treated as a transient failure. Must be
/// positive and no more than half of <paramref name="LeaseDuration"/>, which leaves the rest of the
/// lease for recording the outcome. When <see langword="null"/>, half of the lease duration is used.
/// </param>
public sealed record WorkerOptions(
    TimeSpan PollInterval,
    TimeSpan LeaseDuration,
    int BatchSize,
    TimeSpan? DispatchTimeout = null)
{
    /// <summary>The Phase A defaults.</summary>
    public static WorkerOptions Default { get; } = new(
        PollInterval: TimeSpan.FromSeconds(30),
        LeaseDuration: TimeSpan.FromMinutes(5),
        BatchSize: 20,
        DispatchTimeout: TimeSpan.FromMinutes(2));

    /// <summary>The dispatch timeout in force: the configured value, or half of the lease duration.</summary>
    public TimeSpan EffectiveDispatchTimeout => DispatchTimeout ?? LeaseDuration / 2;

    /// <summary>Checks that every setting is within range.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A setting is not positive, or the dispatch timeout is too long for the lease.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(PollInterval, TimeSpan.Zero, nameof(PollInterval));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(LeaseDuration, TimeSpan.Zero, nameof(LeaseDuration));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(BatchSize, 0, nameof(BatchSize));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(EffectiveDispatchTimeout, TimeSpan.Zero, nameof(DispatchTimeout));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(EffectiveDispatchTimeout, LeaseDuration / 2, nameof(DispatchTimeout));
    }
}
