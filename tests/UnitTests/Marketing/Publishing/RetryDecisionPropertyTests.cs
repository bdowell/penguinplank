using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 28: Retry decisions never repeat an uncertain publish**
/// <para>
/// For any attempt history and last outcome, <see cref="PublishRetryPolicy"/> never decides RetryNow after an
/// uncertain outcome, decides RetryNow only after a confirmed transient failure or rate limit with no remote id and
/// attempts below the maximum, never repeats a succeeded platform, decides each platform independently, and bounds
/// the number of retries.
/// </para>
/// Validates: Requirements 17.1, 17.2, 17.9
/// </summary>
public sealed class RetryDecisionPropertyTests
{
    private const int Iterations = 1000;

    private static readonly AttemptOutcome[] s_uncertainOutcomes =
    [
        AttemptOutcome.Pending,
        AttemptOutcome.TimeoutAfterSend,
        AttemptOutcome.ConnectionLostAfterSend,
        AttemptOutcome.OutcomeUnknown,
    ];

    private static readonly Gen<PublishingPlatform> s_genPlatform = Gen.OneOfConst(
        PublishingPlatform.Facebook,
        PublishingPlatform.Instagram);

    private static readonly Gen<AttemptOutcome> s_genOutcome = Gen.OneOfConst(
        AttemptOutcome.Pending,
        AttemptOutcome.Succeeded,
        AttemptOutcome.TransientFailure,
        AttemptOutcome.RateLimited,
        AttemptOutcome.PlatformRejected,
        AttemptOutcome.TimeoutAfterSend,
        AttemptOutcome.ConnectionLostAfterSend,
        AttemptOutcome.OutcomeUnknown,
        AttemptOutcome.InvalidToken,
        AttemptOutcome.ReconciledNoMatch);

    // Outcomes that leave no doubt whether the attempt produced a post.
    private static readonly AttemptOutcome[] s_definiteOutcomes =
    [
        AttemptOutcome.Succeeded,
        AttemptOutcome.TransientFailure,
        AttemptOutcome.RateLimited,
        AttemptOutcome.PlatformRejected,
        AttemptOutcome.InvalidToken,
        AttemptOutcome.ReconciledNoMatch,
    ];

    private static readonly Gen<AttemptOutcome> s_genOutcomeWithUndefined = Gen.Frequency(
        (9, s_genOutcome),
        (1, Gen.Const((AttemptOutcome)99)));

    private static readonly Gen<AttemptOutcome> s_genUncertainOutcome = Gen.OneOfConst(s_uncertainOutcomes);

    private static readonly Gen<AttemptOutcome> s_genRetryableOutcome = Gen.OneOfConst(
        AttemptOutcome.TransientFailure,
        AttemptOutcome.RateLimited);

    // Remote-id shapes: absent, blank, container id only, post id only, or both.
    private static readonly Gen<int> s_genIdShape = Gen.Int[0, 5];

    private static readonly Gen<int> s_genMaxAttempts = Gen.Frequency(
        (4, Gen.Int[1, 10]),
        (1, Gen.Int[11, 25]));

    private static PublishAttemptRecord Record(PublishingPlatform platform, AttemptOutcome outcome, int idShape, int number)
    {
        string? container = idShape is 2 or 4 ? "container-" + number : idShape == 1 ? "  " : null;
        string? post = idShape is 3 or 4 ? "post-" + number : idShape == 5 ? string.Empty : null;
        DateTimeOffset start = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return new PublishAttemptRecord(
            Guid.NewGuid(),
            platform,
            number,
            number,
            start,
            null,
            null,
            null,
            outcome,
            container,
            post);
    }

    private static Gen<List<PublishAttemptRecord>> GenHistory(
        Gen<PublishingPlatform> genPlatform,
        Gen<AttemptOutcome> genOutcome,
        int maximumLength)
    {
        return Gen.Select(genPlatform, genOutcome, s_genIdShape)
            .List[0, maximumLength]
            .Select(items =>
            {
                var records = new List<PublishAttemptRecord>(items.Count);
                for (int i = 0; i < items.Count; i++)
                {
                    records.Add(Record(items[i].Item1, items[i].Item2, items[i].Item3, i + 1));
                }

                return records;
            });
    }

    private static Gen<List<PublishAttemptRecord>> GenHistoryOf(PublishingPlatform platform, int maximumLength) =>
        GenHistory(Gen.Const(platform), s_genOutcome, maximumLength);

    private static int CountOn(IEnumerable<PublishAttemptRecord> history, PublishingPlatform platform) =>
        history.Count(attempt => attempt.Platform == platform);

    private static bool HasRemoteIdOn(IEnumerable<PublishAttemptRecord> history, PublishingPlatform platform) =>
        history.Any(attempt => attempt.Platform == platform && attempt.HasRemoteId);

    [Fact]
    public void Decide_UncertainLastOutcome_NeverRetriesNow()
    {
        Gen.Select(GenHistory(s_genPlatform, s_genOutcome, 12), s_genUncertainOutcome, s_genPlatform, s_genMaxAttempts)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> history, AttemptOutcome last, PublishingPlatform platform, int max) = sample;

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, last, max);

                    return decision.Kind is RetryDecisionKind.Reconcile or RetryDecisionKind.AlreadyPublished;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_AnyInputs_RetryNowImpliesNoUncertaintyRemoteIdOrSuccessAndBelowMaximum()
    {
        // Independent invariants, not a restatement of the policy: whenever RetryNow is decided, the same-platform
        // history holds no unresolved uncertain attempt, no returned remote id and no success, and is below the maximum.
        Gen.Select(GenHistory(s_genPlatform, s_genOutcomeWithUndefined, 12), s_genOutcome, s_genPlatform, s_genMaxAttempts)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> history, AttemptOutcome last, PublishingPlatform platform, int max) = sample;

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, last, max);

                    if (decision.Kind != RetryDecisionKind.RetryNow)
                    {
                        return true;
                    }

                    IEnumerable<PublishAttemptRecord> samePlatform = history.Where(a => a.Platform == platform);
                    bool onlyDefiniteOutcomes = samePlatform.All(a => s_definiteOutcomes.Contains(a.Outcome));

                    return last is AttemptOutcome.TransientFailure or AttemptOutcome.RateLimited
                        && onlyDefiniteOutcomes
                        && !samePlatform.Any(a => a.Outcome == AttemptOutcome.Succeeded)
                        && !HasRemoteIdOn(history, platform)
                        && CountOn(history, platform) < max;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_AnyUnresolvedUncertainAttemptOrRemoteIdInSamePlatformHistory_NeverRetriesNow()
    {
        Gen.Select(GenHistory(s_genPlatform, s_genOutcome, 12), s_genUncertainOutcome, s_genRetryableOutcome, s_genPlatform, s_genMaxAttempts, Gen.Int[0, 12], Gen.Bool)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> history, AttemptOutcome uncertain, AttemptOutcome last, PublishingPlatform platform, int max, int position, bool useRemoteId) = sample;
                    PublishAttemptRecord poison = useRemoteId
                        ? Record(platform, AttemptOutcome.TransientFailure, 3, 98)
                        : Record(platform, uncertain, 0, 98);
                    history.Insert(position % (history.Count + 1), poison);
                    history.RemoveAll(a => a.Platform == platform && a.Outcome == AttemptOutcome.Succeeded);

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, last, max);

                    return decision.Kind == RetryDecisionKind.Reconcile;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_HistoryOfOnlyDefiniteOutcomesWithoutRemoteIds_RetriesNowBelowMaximum()
    {
        // A ReconciledNoMatch attempt resolves an earlier uncertainty, so it does not block a later retry.
        Gen.Select(s_genPlatform, s_genRetryableOutcome, s_genMaxAttempts, Gen.Int[0, 30], Gen.Int[0, 30])
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, AttemptOutcome last, int max, int rawCount, int resolvedAt) = sample;
                    int count = (rawCount % max) + 1;
                    var history = new List<PublishAttemptRecord>();
                    for (int i = 0; i < count; i++)
                    {
                        AttemptOutcome outcome = i == count - 1
                            ? last
                            : i == resolvedAt % count ? AttemptOutcome.ReconciledNoMatch : AttemptOutcome.TransientFailure;
                        history.Add(Record(platform, outcome, 0, i + 1));
                    }

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, last, max);

                    return count < max
                        ? decision.Kind == RetryDecisionKind.RetryNow
                        : decision.Kind != RetryDecisionKind.RetryNow;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_RepeatAfterNoMatch_AllowedAtMostOncePerPlatform()
    {
        // Independent oracle: simulate unknown outcomes that reconcile to no match over and over. The policy must allow
        // the first repeat and then require the Owner, whatever the interleaving with the other platform.
        Gen.Select(s_genPlatform, Gen.Int[1, 8], Gen.Bool.List[8])
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, int cycles, List<bool> otherFirst) = sample;
                    var history = new List<PublishAttemptRecord>();
                    int allowed = 0;
                    PublishingPlatform other = platform == PublishingPlatform.Facebook ? PublishingPlatform.Instagram : PublishingPlatform.Facebook;

                    for (int cycle = 0; cycle < cycles; cycle++)
                    {
                        if (otherFirst[cycle])
                        {
                            history.Add(Record(other, AttemptOutcome.ReconciledNoMatch, 0, history.Count + 1));
                        }

                        history.Add(Record(platform, AttemptOutcome.TimeoutAfterSend, 0, history.Count + 1));
                        if (RepeatAttemptPolicy.Decide(platform, history) == RepeatAttemptDecision.RepeatAllowed)
                        {
                            allowed++;
                            history[^1] = history[^1] with { Outcome = AttemptOutcome.ReconciledNoMatch };
                        }
                    }

                    return allowed == 1;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_RetryableOutcomeWithNoRemoteIdBelowMaximum_RetriesNow()
    {
        Gen.Select(s_genPlatform, s_genRetryableOutcome, s_genMaxAttempts, Gen.Int[0, 30])
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, AttemptOutcome last, int max, int rawCount) = sample;
                    int count = (rawCount % max) + 1;
                    var history = new List<PublishAttemptRecord>();
                    for (int i = 0; i < count; i++)
                    {
                        history.Add(Record(platform, i < count - 1 ? AttemptOutcome.TransientFailure : last, 0, i + 1));
                    }

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, last, max);

                    return count < max
                        ? decision.Kind == RetryDecisionKind.RetryNow
                        : decision.Kind != RetryDecisionKind.RetryNow;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_PlatformHasSucceededAttempt_ReturnsAlreadyPublishedAndNeverRetries()
    {
        Gen.Select(GenHistory(s_genPlatform, s_genOutcome, 10), s_genPlatform, s_genOutcome, s_genMaxAttempts, Gen.Int[0, 10])
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> history, PublishingPlatform platform, AttemptOutcome last, int max, int position) = sample;
                    history.Insert(position % (history.Count + 1), Record(platform, AttemptOutcome.Succeeded, 3, 99));

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, last, max);

                    return decision.Kind == RetryDecisionKind.AlreadyPublished;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_LastOutcomeSucceeded_ReturnsAlreadyPublished()
    {
        Gen.Select(GenHistory(s_genPlatform, s_genOutcome, 12), s_genPlatform, s_genMaxAttempts)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> history, PublishingPlatform platform, int max) = sample;

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, AttemptOutcome.Succeeded, max);

                    return decision.Kind == RetryDecisionKind.AlreadyPublished;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_OtherPlatformHistoryChanges_FacebookDecisionIsUnchanged()
    {
        Gen.Select(
                GenHistoryOf(PublishingPlatform.Facebook, 8),
                GenHistoryOf(PublishingPlatform.Instagram, 8),
                GenHistoryOf(PublishingPlatform.Instagram, 8),
                s_genOutcome,
                s_genMaxAttempts)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> facebook, List<PublishAttemptRecord> instagramA, List<PublishAttemptRecord> instagramB, AttemptOutcome last, int max) = sample;

                    RetryDecision alone = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, facebook, last, max);
                    RetryDecision withA = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, [.. facebook, .. instagramA], last, max);
                    RetryDecision withB = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, [.. instagramB, .. facebook], last, max);

                    return alone == withA && alone == withB;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_OtherPlatformHistoryChanges_InstagramDecisionIsUnchanged()
    {
        Gen.Select(
                GenHistoryOf(PublishingPlatform.Instagram, 8),
                GenHistoryOf(PublishingPlatform.Facebook, 8),
                GenHistoryOf(PublishingPlatform.Facebook, 8),
                s_genOutcome,
                s_genMaxAttempts)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> instagram, List<PublishAttemptRecord> facebookA, List<PublishAttemptRecord> facebookB, AttemptOutcome last, int max) = sample;

                    RetryDecision alone = PublishRetryPolicy.Decide(PublishingPlatform.Instagram, instagram, last, max);
                    RetryDecision withA = PublishRetryPolicy.Decide(PublishingPlatform.Instagram, [.. instagram, .. facebookA], last, max);
                    RetryDecision withB = PublishRetryPolicy.Decide(PublishingPlatform.Instagram, [.. facebookB, .. instagram], last, max);

                    return alone == withA && alone == withB;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_FacebookSucceededAndInstagramFailed_FacebookIsNeverRetried()
    {
        Gen.Select(
                GenHistoryOf(PublishingPlatform.Instagram, 8),
                s_genOutcome,
                s_genRetryableOutcome,
                s_genMaxAttempts)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> instagram, AttemptOutcome facebookLast, AttemptOutcome instagramLast, int max) = sample;
                    var history = new List<PublishAttemptRecord>
                    {
                        Record(PublishingPlatform.Facebook, AttemptOutcome.Succeeded, 3, 1),
                    };
                    history.AddRange(instagram);
                    history.Add(Record(PublishingPlatform.Instagram, instagramLast, 0, instagram.Count + 1));

                    RetryDecision facebook = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, history, facebookLast, max);

                    return facebook.Kind == RetryDecisionKind.AlreadyPublished;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_RepeatedApplicationWithGrowingHistory_TerminatesWithBoundedRetries()
    {
        Gen.Select(s_genPlatform, s_genMaxAttempts, Gen.Select(s_genOutcome, s_genIdShape).List[1, 30])
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, int max, List<(AttemptOutcome, int)> script) = sample;
                    var history = new List<PublishAttemptRecord>();
                    int retries = 0;
                    bool terminated = false;

                    for (int step = 0; step < script.Count && !terminated; step++)
                    {
                        (AttemptOutcome outcome, int idShape) = script[step];
                        history.Add(Record(platform, outcome, idShape, step + 1));
                        RetryDecision decision = PublishRetryPolicy.Decide(platform, history, outcome, max);
                        if (decision.Kind == RetryDecisionKind.RetryNow)
                        {
                            retries++;
                        }
                        else
                        {
                            terminated = true;
                        }
                    }

                    // Retries never exceed maxAttempts - 1, and a run that is not cut short ends only by exhausting
                    // its script, in which case every step was a retry.
                    return retries <= max - 1 && (terminated || retries == script.Count);
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_AlwaysRetryableOutcomes_StopsAfterExactlyMaximumAttempts()
    {
        Gen.Select(s_genPlatform, s_genMaxAttempts, s_genRetryableOutcome)
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, int max, AttemptOutcome outcome) = sample;
                    var history = new List<PublishAttemptRecord>();
                    int retries = 0;
                    RetryDecision decision;

                    do
                    {
                        history.Add(Record(platform, outcome, 0, history.Count + 1));
                        decision = PublishRetryPolicy.Decide(platform, history, outcome, max);
                        if (decision.Kind == RetryDecisionKind.RetryNow)
                        {
                            retries++;
                        }
                    }
                    while (decision.Kind == RetryDecisionKind.RetryNow && history.Count <= max);

                    return decision.Kind is RetryDecisionKind.GiveUp or RetryDecisionKind.Reconcile
                        && retries == max - 1
                        && history.Count == max;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_SameInputs_IsDeterministic()
    {
        Gen.Select(GenHistory(s_genPlatform, s_genOutcome, 12), s_genOutcome, s_genPlatform, s_genMaxAttempts)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> history, AttemptOutcome last, PublishingPlatform platform, int max) = sample;

                    RetryDecision first = PublishRetryPolicy.Decide(platform, history, last, max);
                    RetryDecision second = PublishRetryPolicy.Decide(platform, [.. history], last, max);

                    return first == second;
                },
                iter: Iterations);
    }
}
