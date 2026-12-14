namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Matches the posts read back from the platform to the attempts of one job and platform. The safety rule is that
/// <see cref="ReconciliationKind.NoMatch"/> is returned only when the read proves that no post of the job exists:
/// absence of evidence, unreadable evidence and a stored platform id that cannot be found are all
/// <see cref="ReconciliationKind.Ambiguous"/>, which keeps the job in <see cref="PublishStatus.PublishingOutcomeUnknown"/>
/// for the Owner. A <see cref="ReconciliationKind.NoMatch"/> permits at most one repeated publish, enforced by
/// <see cref="RepeatAttemptPolicy"/>.
/// </summary>
public static class ReconciliationMatcher
{
    /// <summary>Matches remote posts to the attempts of the snapshot's platform.</summary>
    /// <param name="snapshot">The approval snapshot whose caption and platform identify the post.</param>
    /// <param name="attempts">
    /// Every attempt recorded for ONE job and ONE destination of the snapshot's platform, so a late post of an earlier
    /// attempt can still be matched after a repeat attempt.
    /// </param>
    /// <param name="remotePosts">The recent posts read from the snapshot's platform.</param>
    /// <param name="window">
    /// The half-width of the time window (inclusive) around each attempt's publish call start, or around the attempt
    /// start when no publish call start was recorded. The windows of all attempts are united.
    /// </param>
    /// <returns>
    /// Matched when exactly one post is the job's post. When any attempt stored a remote post id, the id decides:
    /// Matched when exactly one distinct id is stored and that post is in the list, otherwise Ambiguous (the platform
    /// said it created a post, so a missing post is not proof of absence, and several ids mean more than one post).
    /// When no id is stored, posts inside the united window are compared by caption fingerprint: a readable caption that
    /// differs is ignored; a null or blank caption cannot be compared and counts as a possible match. Exactly one
    /// readable match and no unreadable post is Matched; no readable match and no unreadable post is NoMatch; anything
    /// else, including no same-platform attempt at all, is Ambiguous.
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="window"/> is negative.</exception>
    /// <exception cref="ArgumentException">The attempts mix jobs, platforms or destinations, or an attempt belongs to another platform than the snapshot's.</exception>
    public static ReconciliationResult Match(
        ApprovalSnapshot snapshot,
        IReadOnlyList<PublishAttemptRecord> attempts,
        IReadOnlyList<RemotePost> remotePosts,
        TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(attempts);
        ArgumentNullException.ThrowIfNull(remotePosts);
        ArgumentOutOfRangeException.ThrowIfLessThan(window, TimeSpan.Zero);
        AttemptHistoryScope.EnsureSingleScope(snapshot.Content.Platform, attempts);

        if (attempts.Count == 0)
        {
            return ReconciliationResult.Ambiguous;
        }

        List<PublishAttemptRecord> samePlatform = [.. attempts];
        List<string> storedIds = [.. samePlatform
            .Where(attempt => !string.IsNullOrWhiteSpace(attempt.RemotePostId))
            .Select(attempt => attempt.RemotePostId!)
            .Distinct(StringComparer.Ordinal)];
        if (storedIds.Count > 0)
        {
            return MatchStoredId(storedIds, remotePosts);
        }

        return MatchCaption(snapshot, samePlatform, remotePosts, window);
    }

    private static ReconciliationResult MatchStoredId(List<string> storedIds, IReadOnlyList<RemotePost> remotePosts)
    {
        if (storedIds.Count != 1)
        {
            return ReconciliationResult.Ambiguous;
        }

        RemotePost? found = remotePosts.FirstOrDefault(post => string.Equals(post.RemoteId, storedIds[0], StringComparison.Ordinal));
        return found is null
            ? ReconciliationResult.Ambiguous
            : ReconciliationResult.Matched(found.RemoteId, found.Url);
    }

    private static ReconciliationResult MatchCaption(
        ApprovalSnapshot snapshot,
        List<PublishAttemptRecord> attempts,
        IReadOnlyList<RemotePost> remotePosts,
        TimeSpan window)
    {
        List<DateTimeOffset> anchors = [.. attempts.Select(attempt => attempt.PublishCallStartedAtUtc ?? attempt.StartedAtUtc)];
        string fingerprint = CaptionFingerprint.Compute(snapshot.Content.Caption);

        var readableMatches = new Dictionary<string, RemotePost>(StringComparer.Ordinal);
        var unreadable = new HashSet<string>(StringComparer.Ordinal);
        foreach (RemotePost post in remotePosts.Where(post => IsInAnyWindow(post.CreatedAtUtc, anchors, window)))
        {
            if (string.IsNullOrWhiteSpace(post.Caption))
            {
                unreadable.Add(post.RemoteId);
            }
            else if (string.Equals(CaptionFingerprint.Compute(post.Caption), fingerprint, StringComparison.Ordinal))
            {
                readableMatches.TryAdd(post.RemoteId, post);
            }
        }

        // A post listed with a readable matching caption is a candidate even if the same id was also listed without one.
        unreadable.ExceptWith(readableMatches.Keys);

        if (unreadable.Count > 0 || readableMatches.Count > 1)
        {
            return ReconciliationResult.Ambiguous;
        }

        return readableMatches.Count == 1
            ? ReconciliationResult.Matched(readableMatches.Values.First().RemoteId, readableMatches.Values.First().Url)
            : ReconciliationResult.NoMatch;
    }

    private static bool IsInAnyWindow(DateTimeOffset createdAtUtc, List<DateTimeOffset> anchors, TimeSpan window) =>
        anchors.Any(anchor => createdAtUtc >= anchor - window && createdAtUtc <= anchor + window);
}
