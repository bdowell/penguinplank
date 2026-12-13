namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The single lateness rule for a scheduled post. There is no second grace value.</summary>
public static class ScheduleWindowPolicy
{
    /// <summary>Returns true when the delay past the planned instant is strictly greater than the tolerance.</summary>
    /// <param name="now">The current instant.</param>
    /// <param name="plannedUtc">The planned publication instant.</param>
    /// <param name="tolerance">The late-start tolerance. Must not be negative; zero makes any delay late.</param>
    /// <returns>
    /// <see langword="true"/> when <c>now - plannedUtc &gt; tolerance</c>. A delay exactly equal to the tolerance,
    /// or any instant before <paramref name="plannedUtc"/>, is not late.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative.</exception>
    public static bool IsLate(DateTimeOffset now, DateTimeOffset plannedUtc, TimeSpan tolerance)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tolerance, TimeSpan.Zero);

        return now - plannedUtc > tolerance;
    }
}
