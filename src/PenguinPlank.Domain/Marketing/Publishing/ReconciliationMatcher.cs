namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Matches the posts read back from the platform to one attempt. The stored remote post id is used first. Only when no
/// id is stored does the matcher use the caption fingerprint within a time window around the attempt's publish call.
/// Two or more qualifying posts are never reported as <see cref="ReconciliationKind.NoMatch"/>.
/// </summary>
public static class ReconciliationMatcher
{
    /// <summary>Matches remote posts to an attempt.</summary>
    /// <param name="snapshot">The approval snapshot whose caption identifies the post.</param>
    /// <param name="attempt">The attempt being reconciled.</param>
    /// <param name="remotePosts">The recent posts read from the attempt's platform.</param>
    /// <param name="window">
    /// The half-width of the time window (inclusive) around the attempt's publish call start, or the attempt start when no
    /// publish call start was recorded.
    /// </param>
    /// <returns>Matched, NoMatch or Ambiguous.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="window"/> is negative.</exception>
    public static ReconciliationResult Match(
        ApprovalSnapshot snapshot,
        PublishAttemptRecord attempt,
        IReadOnlyList<RemotePost> remotePosts,
        TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(attempt);
        ArgumentNullException.ThrowIfNull(remotePosts);
        ArgumentOutOfRangeException.ThrowIfLessThan(window, TimeSpan.Zero);

        if (!string.IsNullOrWhiteSpace(attempt.RemotePostId))
        {
            return Single(DistinctById(remotePosts.Where(post => string.Equals(post.RemoteId, attempt.RemotePostId, StringComparison.Ordinal))));
        }

        DateTimeOffset anchor = attempt.PublishCallStartedAtUtc ?? attempt.StartedAtUtc;
        DateTimeOffset from = anchor - window;
        DateTimeOffset to = anchor + window;
        string fingerprint = CaptionFingerprint.Compute(snapshot.Content.Caption);

        return Single(DistinctById(remotePosts.Where(post =>
            post.Caption is not null
            && post.CreatedAtUtc >= from
            && post.CreatedAtUtc <= to
            && string.Equals(CaptionFingerprint.Compute(post.Caption), fingerprint, StringComparison.Ordinal))));
    }

    private static List<RemotePost> DistinctById(IEnumerable<RemotePost> posts) =>
        posts.GroupBy(post => post.RemoteId, StringComparer.Ordinal).Select(group => group.First()).ToList();

    private static ReconciliationResult Single(List<RemotePost> candidates) =>
        candidates.Count switch
        {
            0 => ReconciliationResult.NoMatch,
            1 => ReconciliationResult.Matched(candidates[0].RemoteId, candidates[0].Url),
            _ => ReconciliationResult.Ambiguous,
        };
}
