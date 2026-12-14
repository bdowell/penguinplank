using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 28: Retry decisions never repeat an uncertain publish**
/// <para>
/// For any attempt history of one job and destination, <see cref="PublishRetryPolicy"/> never retries after an uncertain
/// outcome or while an uncertain attempt or returned post id is in the history, retries a pre-send failure only within
/// the preparation budget and a confirmed publication refusal only while the automatic repeat is unspent and the
/// publication budget allows, never restores the spent repeat, never repeats a succeeded platform, bounds retries, and
/// fails closed on a history that mixes jobs, platforms or destinations.
/// </para>
/// Validates: Requirements 17.1, 17.2, 17.6, 17.9, 17.10, 17.22, 17.23, 17.24, 17.25, 17.26, 17.27, 17.28
/// </summary>
public sealed class RetryDecisionPropertyTests
{
    private const int Iterations = 1000;
    private const string Destination = "destination-1";

    private static readonly Guid s_job = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    private static readonly AttemptOutcome[] s_uncertainOutcomes =
    [
        AttemptOutcome.Pending,
        AttemptOutcome.TimeoutAfterSend,
        AttemptOutcome.ConnectionLostAfterSend,
        AttemptOutcome.OutcomeUnknown,
    ];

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

    private static readonly Gen<PublishingPlatform> s_genPlatform = Gen.OneOfConst(PublishingPlatform.Facebook, PublishingPlatform.Instagram);

    private static readonly Gen<AttemptOutcome> s_genOutcome = Gen.Frequency(
        (9, Gen.OneOfConst(
            AttemptOutcome.Pending,
            AttemptOutcome.Succeeded,
            AttemptOutcome.TransientFailure,
            AttemptOutcome.RateLimited,
            AttemptOutcome.PlatformRejected,
            AttemptOutcome.TimeoutAfterSend,
            AttemptOutcome.ConnectionLostAfterSend,
            AttemptOutcome.OutcomeUnknown,
            AttemptOutcome.InvalidToken,
            AttemptOutcome.ReconciledNoMatch)),
        (1, Gen.Const((AttemptOutcome)99)));

    private static readonly Gen<AttemptOutcome> s_genOutcomeWithoutSuccess = Gen.OneOfConst(
        AttemptOutcome.Pending,
        AttemptOutcome.TransientFailure,
        AttemptOutcome.RateLimited,
        AttemptOutcome.PlatformRejected,
        AttemptOutcome.TimeoutAfterSend,
        AttemptOutcome.ConnectionLostAfterSend,
        AttemptOutcome.OutcomeUnknown,
        AttemptOutcome.InvalidToken,
        AttemptOutcome.ReconciledNoMatch);

    private static readonly Gen<AttemptOutcome> s_genUncertainOutcome = Gen.OneOfConst(s_uncertainOutcomes);

    private static readonly Gen<AttemptOutcome> s_genRetryableOutcome = Gen.OneOfConst(AttemptOutcome.TransientFailure, AttemptOutcome.RateLimited);

    // Refusal-only prefix outcomes: confirmed refusals and the one repeat marker, never an uncertainty.
    private static readonly Gen<AttemptOutcome> s_genResolvedRefusal = Gen.OneOfConst(
        AttemptOutcome.TransientFailure,
        AttemptOutcome.RateLimited,
        AttemptOutcome.ReconciledNoMatch);

    // Remote-id shapes: 0 none, 1 blank container, 2 container only, 3 post only, 4 both, 5 blank post.
    private static readonly Gen<int> s_genIdShape = Gen.Int[0, 5];

    private static readonly Gen<RetryLimits> s_genLimits = Gen.Select(
        Gen.Frequency((4, Gen.Int[1, 10]), (1, Gen.Int[11, 25])),
        Gen.Frequency((4, Gen.Int[1, 10]), (1, Gen.Int[11, 25])),
        (preparation, publication) => new RetryLimits(preparation, publication));

    private static PublishAttemptRecord Record(
        PublishingPlatform platform,
        int number,
        AttemptOutcome outcome,
        int idShape,
        bool callStarted,
        Guid? job = null,
        string destination = Destination)
    {
        string? container = idShape is 2 or 4 ? "container-" + number : idShape == 1 ? "  " : null;
        string? post = idShape is 3 or 4 ? "post-" + number : idShape == 5 ? string.Empty : null;
        DateTimeOffset start = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return new PublishAttemptRecord(
            Guid.NewGuid(),
            job ?? s_job,
            platform,
            destination,
            number,
            number,
            start,
            callStarted ? start : null,
            null,
            null,
            outcome,
            container,
            post);
    }

    private static Gen<List<PublishAttemptRecord>> GenHistory(
        Gen<PublishingPlatform> genPlatform,
        Gen<AttemptOutcome> genOutcome,
        int minimumLength,
        int maximumLength)
    {
        // One platform per history: the list shares the first sampled platform.
        return Gen.Select(genPlatform, Gen.Select(genOutcome, s_genIdShape, Gen.Bool).List[minimumLength, maximumLength])
            .Select(sample =>
            {
                var records = new List<PublishAttemptRecord>(sample.Item2.Count);
                for (int i = 0; i < sample.Item2.Count; i++)
                {
                    records.Add(Record(sample.Item1, i + 1, sample.Item2[i].Item1, sample.Item2[i].Item2, sample.Item2[i].Item3));
                }

                return records;
            });
    }

    private static AttemptOutcome LastOutcome(List<PublishAttemptRecord> history) => history[^1].Outcome;

    private static Gen<(List<PublishAttemptRecord> History, PublishingPlatform Platform)> GenHistoryWithLast(Gen<AttemptOutcome> genLast, Gen<AttemptOutcome> genPrefix, int maximumPrefixLength)
    {
        return Gen.Select(s_genPlatform, Gen.Select(genPrefix, s_genIdShape, Gen.Bool).List[0, maximumPrefixLength], genLast, s_genIdShape, Gen.Bool)
            .Select(sample =>
            {
                var records = new List<PublishAttemptRecord>();
                for (int i = 0; i < sample.Item2.Count; i++)
                {
                    records.Add(Record(sample.Item1, i + 1, sample.Item2[i].Item1, sample.Item2[i].Item2, sample.Item2[i].Item3));
                }

                records.Add(Record(sample.Item1, records.Count + 1, sample.Item3, sample.Item4, sample.Item5));
                return (records, sample.Item1);
            });
    }

    [Fact]
    public void Decide_UncertainLastOutcome_NeverRetries()
    {
        Gen.Select(GenHistoryWithLast(s_genUncertainOutcome, s_genOutcome, 11), s_genLimits)
            .Sample(
                sample =>
                {
                    ((List<PublishAttemptRecord> history, PublishingPlatform platform), RetryLimits limits) = sample;

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, LastOutcome(history), limits);

                    return decision.Kind is RetryDecisionKind.Reconcile or RetryDecisionKind.AlreadyPublished;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_AnyInputs_RetryImpliesCleanHistoryAndRemainingBudget()
    {
        // Independent invariants, not a restatement of the policy: whenever a retry is decided, the history holds only
        // definite outcomes, no returned post id and no success; a publication retry also needs the repeat unspent and
        // the publication count below its maximum; a preparation retry needs the preparation count below its maximum.
        Gen.Select(GenHistory(s_genPlatform, s_genOutcome, 1, 12), s_genLimits)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> history, RetryLimits limits) = sample;
                    PublishingPlatform platform = history[0].Platform;

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, LastOutcome(history), limits);

                    if (decision.Kind is not (RetryDecisionKind.RetryPreparation or RetryDecisionKind.RetryPublication))
                    {
                        return true;
                    }

                    bool common = LastOutcome(history) is AttemptOutcome.TransientFailure or AttemptOutcome.RateLimited
                        && history.All(a => s_definiteOutcomes.Contains(a.Outcome))
                        && !history.Any(a => a.Outcome == AttemptOutcome.Succeeded)
                        && !history.Any(a => !string.IsNullOrWhiteSpace(a.RemotePostId));
                    int preparations = history.Count(a => !a.IsPublicationAttempt);
                    int publications = history.Count(a => a.IsPublicationAttempt);

                    return decision.Kind == RetryDecisionKind.RetryPreparation
                        ? common && !history[^1].IsPublicationAttempt && preparations < limits.MaxPreparationAttempts
                        : common
                            && history[^1].IsPublicationAttempt
                            && !history.Any(a => a.Outcome == AttemptOutcome.ReconciledNoMatch)
                            && publications < limits.MaxPublicationAttempts;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_UnresolvedUncertainAttemptOrRemotePostIdAnywhereInHistory_NeverRetries()
    {
        Gen.Select(
                GenHistoryWithLast(s_genRetryableOutcome, s_genResolvedRefusal, 10),
                s_genUncertainOutcome,
                s_genLimits,
                Gen.Int[0, 12],
                Gen.Bool,
                Gen.Bool)
            .Sample(
                sample =>
                {
                    ((List<PublishAttemptRecord> history, PublishingPlatform platform), AttemptOutcome uncertain, RetryLimits limits, int position, bool useRemoteId, bool callStarted) = sample;
                    PublishAttemptRecord poison = useRemoteId
                        ? Record(platform, 0, AttemptOutcome.TransientFailure, 3, callStarted)
                        : Record(platform, 0, uncertain, 0, callStarted);
                    history.Insert(position % history.Count, poison);
                    List<PublishAttemptRecord> numbered = [.. history.Select((attempt, index) => attempt with { AttemptNumber = index + 1 })];

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, numbered, LastOutcome(numbered), limits);

                    return decision.Kind == RetryDecisionKind.Reconcile;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_CleanRefusalHistories_FollowThePreparationAndPublicationBudgets()
    {
        // Independent oracle: counts built directly from the generated shape, not from the policy.
        Gen.Select(s_genPlatform, s_genLimits, s_genRetryableOutcome, Gen.Int[0, 12], Gen.Int[0, 12], Gen.Bool, Gen.Bool)
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, RetryLimits limits, AttemptOutcome last, int priorPreparations, int priorPublications, bool repeatSpent, bool lastIsPublication) = sample;
                    bool spent = repeatSpent && priorPublications > 0;
                    var history = new List<PublishAttemptRecord>();
                    for (int i = 0; i < priorPreparations; i++)
                    {
                        history.Add(Record(platform, history.Count + 1, AttemptOutcome.TransientFailure, 0, false));
                    }

                    for (int i = 0; i < priorPublications; i++)
                    {
                        AttemptOutcome outcome = spent && i == 0 ? AttemptOutcome.ReconciledNoMatch : AttemptOutcome.RateLimited;
                        history.Add(Record(platform, history.Count + 1, outcome, 0, true));
                    }

                    history.Add(Record(platform, history.Count + 1, last, 0, lastIsPublication));
                    int preparationCount = priorPreparations + (lastIsPublication ? 0 : 1);
                    int publicationCount = priorPublications + (lastIsPublication ? 1 : 0);

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, last, limits);

                    RetryDecisionKind expected = lastIsPublication
                        ? !spent && publicationCount < limits.MaxPublicationAttempts ? RetryDecisionKind.RetryPublication : RetryDecisionKind.HoldRetriesExhausted
                        : preparationCount < limits.MaxPreparationAttempts ? RetryDecisionKind.RetryPreparation : RetryDecisionKind.HoldRetriesExhausted;
                    int expectedStep = lastIsPublication ? publicationCount - 1 : preparationCount - 1;

                    return decision.Kind == expected
                        && (decision.Kind == RetryDecisionKind.HoldRetriesExhausted || decision.BackoffStep == expectedStep);
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_SpentRepeatAndLaterConfirmedRefusal_NeverRestoresTheRepeat()
    {
        Gen.Select(
                s_genPlatform,
                s_genLimits,
                s_genRetryableOutcome,
                Gen.Select(s_genRetryableOutcome, Gen.Bool).List[0, 6],
                Gen.Int[0, 6])
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, RetryLimits limits, AttemptOutcome last, List<(AttemptOutcome, bool)> prefix, int markerAt) = sample;
                    var history = new List<PublishAttemptRecord>();
                    int marker = markerAt % (prefix.Count + 1);
                    for (int i = 0; i <= prefix.Count; i++)
                    {
                        if (i == marker)
                        {
                            history.Add(Record(platform, history.Count + 1, AttemptOutcome.ReconciledNoMatch, 0, true));
                        }

                        if (i < prefix.Count)
                        {
                            history.Add(Record(platform, history.Count + 1, prefix[i].Item1, 0, prefix[i].Item2));
                        }
                    }

                    history.Add(Record(platform, history.Count + 1, last, 0, true));

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, history, last, limits);

                    return decision.Kind == RetryDecisionKind.HoldRetriesExhausted;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_HistoryHasSucceededAttempt_ReturnsAlreadyPublished()
    {
        Gen.Select(GenHistory(s_genPlatform, s_genOutcomeWithoutSuccess, 0, 10), s_genLimits, Gen.Int[0, 10], s_genOutcome)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> prefix, RetryLimits limits, int position, AttemptOutcome last) = sample;
                    PublishingPlatform platform = prefix.Count > 0 ? prefix[0].Platform : PublishingPlatform.Facebook;
                    List<PublishAttemptRecord> history = [.. prefix];
                    history.Insert(position % (history.Count + 1), Record(platform, 0, AttemptOutcome.Succeeded, 3, true));
                    history.Add(Record(platform, 0, last, 0, true));
                    List<PublishAttemptRecord> numbered = [.. history.Select((attempt, index) => attempt with { AttemptNumber = index + 1 })];

                    RetryDecision decision = PublishRetryPolicy.Decide(platform, numbered, last, limits);

                    return decision.Kind == RetryDecisionKind.AlreadyPublished;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_LastOutcomeSucceeded_ReturnsAlreadyPublished()
    {
        Gen.Select(GenHistoryWithLast(Gen.Const(AttemptOutcome.Succeeded), s_genOutcome, 10), s_genLimits)
            .Sample(
                sample =>
                {
                    ((List<PublishAttemptRecord> history, PublishingPlatform platform), RetryLimits limits) = sample;

                    return PublishRetryPolicy.Decide(platform, history, AttemptOutcome.Succeeded, limits).Kind == RetryDecisionKind.AlreadyPublished;
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_HistoryMixingJobsPlatformsOrDestinations_ThrowsForEveryPosition()
    {
        Gen.Select(GenHistory(s_genPlatform, s_genOutcome, 2, 10), s_genLimits, Gen.Int[0, 9], Gen.Int[0, 2])
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> history, RetryLimits limits, int position, int kind) = sample;
                    PublishingPlatform platform = history[0].Platform;
                    int index = position % history.Count;
                    history[index] = kind switch
                    {
                        0 => history[index] with { JobId = Guid.NewGuid() },
                        1 => history[index] with { Destination = "another-destination" },
                        _ => history[index] with { Platform = platform == PublishingPlatform.Facebook ? PublishingPlatform.Instagram : PublishingPlatform.Facebook },
                    };

                    return ThrowsArgumentException(() => PublishRetryPolicy.Decide(platform, history, LastOutcome(history), limits))
                        && ThrowsArgumentException(() => RepeatAttemptPolicy.Decide(platform, history));
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_JobAndDestinationIdentity_NeverChangesTheDecision()
    {
        // Separate jobs: the identity of the job and destination is irrelevant, only the job's own history counts.
        Gen.Select(GenHistory(s_genPlatform, s_genOutcome, 1, 12), s_genLimits)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> history, RetryLimits limits) = sample;
                    PublishingPlatform platform = history[0].Platform;
                    Guid otherJob = Guid.NewGuid();
                    List<PublishAttemptRecord> relabelled = [.. history.Select(a => a with { JobId = otherJob, Destination = "other-destination" })];

                    return PublishRetryPolicy.Decide(platform, history, LastOutcome(history), limits)
                        == PublishRetryPolicy.Decide(platform, relabelled, LastOutcome(relabelled), limits);
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_PlatformLabel_NeverChangesTheDecision()
    {
        // Facebook and Instagram follow the same rules and share no state.
        Gen.Select(GenHistory(Gen.Const(PublishingPlatform.Facebook), s_genOutcome, 1, 12), s_genLimits)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> facebook, RetryLimits limits) = sample;
                    List<PublishAttemptRecord> instagram = [.. facebook.Select(a => a with { Platform = PublishingPlatform.Instagram })];

                    return PublishRetryPolicy.Decide(PublishingPlatform.Facebook, facebook, LastOutcome(facebook), limits)
                        == PublishRetryPolicy.Decide(PublishingPlatform.Instagram, instagram, LastOutcome(instagram), limits);
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_RepeatAfterNoMatch_AllowedAtMostOncePerJob()
    {
        // Independent oracle: unknown outcomes that reconcile to no match over and over. The repeat is allowed the
        // first time only.
        Gen.Select(s_genPlatform, Gen.Int[1, 8])
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, int cycles) = sample;
                    var history = new List<PublishAttemptRecord>();
                    int allowed = 0;

                    for (int cycle = 0; cycle < cycles; cycle++)
                    {
                        history.Add(Record(platform, history.Count + 1, AttemptOutcome.TimeoutAfterSend, 0, true));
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
    public void Decide_GrowingHistoryOfRefusals_BoundsRetriesByBothBudgets()
    {
        Gen.Select(s_genPlatform, s_genLimits, s_genRetryableOutcome, Gen.Bool.List[1, 60])
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, RetryLimits limits, AttemptOutcome outcome, List<bool> callStarts) = sample;
                    var history = new List<PublishAttemptRecord>();
                    int preparationRetries = 0;
                    int publicationRetries = 0;

                    foreach (bool callStarted in callStarts)
                    {
                        history.Add(Record(platform, history.Count + 1, outcome, 0, callStarted));
                        RetryDecision decision = PublishRetryPolicy.Decide(platform, history, outcome, limits);
                        preparationRetries += decision.Kind == RetryDecisionKind.RetryPreparation ? 1 : 0;
                        publicationRetries += decision.Kind == RetryDecisionKind.RetryPublication ? 1 : 0;
                        if (decision.Kind is not (RetryDecisionKind.RetryPreparation or RetryDecisionKind.RetryPublication))
                        {
                            break;
                        }
                    }

                    return preparationRetries <= limits.MaxPreparationAttempts - 1
                        && publicationRetries <= limits.MaxPublicationAttempts - 1;
                },
                iter: Iterations);
    }

    [Fact]
    public void ToEvent_AnyDecisionAndStatus_IsNullOrAcceptedByTheMachine()
    {
        Gen.Select(Gen.Enum<PublishStatus>(), Gen.OneOfConst(
                RetryDecisionKind.Reconcile,
                RetryDecisionKind.GiveUp,
                RetryDecisionKind.AlreadyPublished,
                RetryDecisionKind.RetryPreparation,
                RetryDecisionKind.RetryPublication,
                RetryDecisionKind.HoldRetriesExhausted))
            .Sample(
                sample =>
                {
                    (PublishStatus status, RetryDecisionKind kind) = sample;

                    PublishEvent? publishEvent = PublishRetryPolicy.ToEvent(status, new RetryDecision(kind, 0));

                    return publishEvent is not { } mapped
                        || (PublishStatusMachine.Apply(status, mapped).IsAllowed
                            && status is PublishStatus.Preparing or PublishStatus.Publishing);
                },
                iter: Iterations);
    }

    [Fact]
    public void Decide_SameInputs_IsDeterministic()
    {
        Gen.Select(GenHistory(s_genPlatform, s_genOutcome, 1, 12), s_genLimits)
            .Sample(
                sample =>
                {
                    (List<PublishAttemptRecord> history, RetryLimits limits) = sample;
                    PublishingPlatform platform = history[0].Platform;

                    RetryDecision first = PublishRetryPolicy.Decide(platform, history, LastOutcome(history), limits);
                    RetryDecision second = PublishRetryPolicy.Decide(platform, [.. history], LastOutcome(history), limits);

                    return first == second;
                },
                iter: Iterations);
    }

    private static bool ThrowsArgumentException(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }
}
