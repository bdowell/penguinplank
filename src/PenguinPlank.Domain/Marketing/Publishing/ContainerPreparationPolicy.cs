namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Decides when an Instagram media container may be created ahead of the planned publication.</summary>
public static class ContainerPreparationPolicy
{
    /// <summary>The longest time before the planned instant at which a container may be prepared.</summary>
    public static readonly TimeSpan MaximumLeadCeiling = TimeSpan.FromHours(24);

    /// <summary>Evaluates container preparation for one post.</summary>
    /// <remarks>
    /// For Instagram the result is <see cref="ContainerPreparation.Eligible"/> when
    /// <c>plannedUtc - leadWindow &lt;= now &lt; plannedUtc</c> (window start inclusive, planned instant exclusive)
    /// and <c>plannedUtc - now</c> is at most <see cref="MaximumLeadCeiling"/>. The ceiling is a second, independent
    /// bound: the effective window opens at <c>plannedUtc - min(leadWindow, 24 h)</c>, so a lead window longer than
    /// 24 hours behaves as exactly 24 hours, and a shorter one is unchanged. Facebook is always
    /// <see cref="ContainerPreparation.NotApplicable"/>, whatever the other inputs are.
    /// </remarks>
    /// <param name="platform">The target platform.</param>
    /// <param name="plannedUtc">The planned publication instant.</param>
    /// <param name="now">The current instant.</param>
    /// <param name="leadWindow">How long before <paramref name="plannedUtc"/> preparation may start. Must not be negative.</param>
    /// <returns>The preparation decision.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="leadWindow"/> is negative.</exception>
    public static ContainerPreparation Evaluate(
        PublishingPlatform platform,
        DateTimeOffset plannedUtc,
        DateTimeOffset now,
        TimeSpan leadWindow)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(leadWindow, TimeSpan.Zero);

        if (platform != PublishingPlatform.Instagram)
        {
            return ContainerPreparation.NotApplicable;
        }

        TimeSpan effectiveLead = leadWindow < MaximumLeadCeiling ? leadWindow : MaximumLeadCeiling;
        DateTimeOffset windowStart = plannedUtc - effectiveLead;

        return now >= windowStart && now < plannedUtc
            ? ContainerPreparation.Eligible
            : ContainerPreparation.NotInWindow;
    }
}
