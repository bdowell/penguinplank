namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Decides whether a post may be published yet. It applies to both platforms and knows nothing about
/// containers or lead windows.
/// </summary>
public static class PublicationEligibilityPolicy
{
    /// <summary>Returns <see cref="PublicationEligibility.Eligible"/> only when <paramref name="now"/> is at or after <paramref name="plannedUtc"/>.</summary>
    /// <param name="plannedUtc">The planned publication instant. It is inclusive: at this instant the post is eligible.</param>
    /// <param name="now">The current instant, supplied by the caller from its <see cref="TimeProvider"/>.</param>
    /// <returns><see cref="PublicationEligibility.Eligible"/> when <c>now &gt;= plannedUtc</c>; otherwise <see cref="PublicationEligibility.NotYetDue"/>.</returns>
    public static PublicationEligibility Evaluate(DateTimeOffset plannedUtc, DateTimeOffset now) =>
        now >= plannedUtc ? PublicationEligibility.Eligible : PublicationEligibility.NotYetDue;
}
