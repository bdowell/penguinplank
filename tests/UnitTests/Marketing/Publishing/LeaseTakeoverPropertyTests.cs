using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 40: Lease takeover never repeats a potentially successful publication**
/// Validates: Requirements 17.18, 17.19, 17.20.
/// **Feature: social-publishing-g2, Property 41: A stale fencing token cannot record an outcome** (policy part:
/// the accept decision only; the store interleaving is covered by integration tests)
/// Validates: Requirements 17.17, 17.18, 17.21.
/// </summary>
/// <remarks>Each property runs 1000 samples. Instants are biased to the lease expiry boundary.</remarks>
public class LeaseTakeoverPropertyTests
{
    private const int Iterations = 1000;

    private static readonly DateTimeOffset s_baseInstant = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly Gen<PublishingPlatform> s_genPlatform =
        Gen.OneOfConst(PublishingPlatform.Facebook, PublishingPlatform.Instagram);

    private static readonly Gen<DateTimeOffset> s_genInstant =
        Gen.Int[-100_000, 100_000].Select(seconds => s_baseInstant.AddSeconds(seconds));

    private static readonly Gen<DateTimeOffset?> s_genOptionalInstant =
        Gen.Bool.SelectMany(has => has ? s_genInstant.Select(i => (DateTimeOffset?)i) : Gen.Const((DateTimeOffset?)null));

    // Every defined outcome plus an undefined one, with the id shape as a bit mask: 1 = container id, 2 = post id.
    private static readonly Gen<(AttemptOutcome Outcome, int IdShape)> s_genOutcomeAndIds =
        Gen.Select(Gen.OneOfConst([.. Enum.GetValues<AttemptOutcome>(), (AttemptOutcome)99]), Gen.Int[0, 3], (outcome, idShape) => (outcome, idShape));

    private static readonly Gen<(PublishAttemptRecord Attempt, DateTimeOffset Expiry, DateTimeOffset Now)> s_genCase =
        Gen.Select(
            s_genPlatform,
            s_genOptionalInstant,
            s_genOptionalInstant,
            s_genOutcomeAndIds,
            s_genInstant,
            Gen.Int[0, 5],
            Gen.Int[-100_000, 100_000],
            (platform, callStarted, outcomeRecorded, outcomeAndIds, expiry, kind, rawSeconds) =>
            {
                var attempt = new PublishAttemptRecord(
                    Guid.NewGuid(),
                    platform,
                    1,
                    1,
                    s_baseInstant,
                    callStarted,
                    outcomeRecorded,
                    null,
                    outcomeAndIds.Outcome,
                    (outcomeAndIds.IdShape & 1) != 0 ? "container" : null,
                    (outcomeAndIds.IdShape & 2) != 0 ? "post" : null);
                DateTimeOffset now = kind switch
                {
                    0 => expiry,
                    1 => expiry.AddSeconds(-1),
                    2 => expiry.AddSeconds(1),
                    _ => expiry.AddSeconds(rawSeconds),
                };

                return (attempt, expiry, now);
            });

    [Fact]
    public void Decide_AnyStartedPublishCallWithoutOutcome_NeverReRunSafe()
    {
        s_genCase.Sample(
            c =>
            {
                TakeoverDecision decision = AttemptTakeoverPolicy.Decide(c.Attempt, c.Expiry, c.Now);

                if (c.Attempt.HasOutstandingPublishCall)
                {
                    Assert.NotEqual(TakeoverDecision.ReRunSafe, decision);
                    Assert.Equal(
                        c.Now >= c.Expiry ? TakeoverDecision.OutcomeUnknown : TakeoverDecision.LeaseHeld,
                        decision);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Decide_ReRunSafe_OnlyWhenLeaseExpiredAndNoPublishCallStarted()
    {
        s_genCase.Sample(
            c =>
            {
                TakeoverDecision decision = AttemptTakeoverPolicy.Decide(c.Attempt, c.Expiry, c.Now);

                // ReRunSafe is possible only for an expired lease with no publish call start and no sign of a post: no
                // post id and an outcome that is either none yet or a definite no-post outcome.
                AttemptOutcome[] noPostOutcomes =
                [
                    AttemptOutcome.Pending,
                    AttemptOutcome.TransientFailure,
                    AttemptOutcome.RateLimited,
                    AttemptOutcome.PlatformRejected,
                    AttemptOutcome.InvalidToken,
                    AttemptOutcome.ReconciledNoMatch,
                ];
                bool consistentNoCall = c.Attempt.PublishCallStartedAtUtc is null
                    && c.Attempt.RemotePostId is null
                    && noPostOutcomes.Contains(c.Attempt.Outcome);

                Assert.Equal(c.Now >= c.Expiry && consistentNoCall, decision == TakeoverDecision.ReRunSafe);
                Assert.Equal(c.Now < c.Expiry, decision == TakeoverDecision.LeaseHeld);
            },
            iter: Iterations);
    }

    [Fact]
    public void Decide_RecordedSendTimeOutcomeOrPostId_NeverReRunSafeWhateverTheCallStart()
    {
        s_genCase.Sample(
            c =>
            {
                bool uncertainOutcome = c.Attempt.Outcome is AttemptOutcome.TimeoutAfterSend
                    or AttemptOutcome.ConnectionLostAfterSend
                    or AttemptOutcome.OutcomeUnknown;
                TakeoverDecision decision = AttemptTakeoverPolicy.Decide(c.Attempt, c.Expiry, c.Now);

                if (uncertainOutcome || c.Attempt.RemotePostId is not null)
                {
                    Assert.NotEqual(TakeoverDecision.ReRunSafe, decision);
                    Assert.Equal(c.Now >= c.Expiry, decision == TakeoverDecision.OutcomeUnknown);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Decide_PlatformDoesNotChangeDecision()
    {
        s_genCase.Sample(
            c =>
            {
                PublishAttemptRecord facebook = c.Attempt with { Platform = PublishingPlatform.Facebook };
                PublishAttemptRecord instagram = c.Attempt with { Platform = PublishingPlatform.Instagram };

                Assert.Equal(
                    AttemptTakeoverPolicy.Decide(facebook, c.Expiry, c.Now),
                    AttemptTakeoverPolicy.Decide(instagram, c.Expiry, c.Now));
            },
            iter: Iterations);
    }

    [Fact]
    public void ToEvent_AnyDecision_NeverMapsStartedCallToReRunEvent()
    {
        s_genCase.Sample(
            c =>
            {
                PublishEvent? applied = AttemptTakeoverPolicy.ToEvent(AttemptTakeoverPolicy.Decide(c.Attempt, c.Expiry, c.Now));

                if (c.Attempt.PublishCallStartedAtUtc.HasValue)
                {
                    Assert.NotEqual(PublishEvent.LeaseExpiredReRunSafe, applied);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Accept_AnyInputs_TrueExactlyWhenBothMatch()
    {
        Gen.Select(
            Gen.Long[0, 5],
            Gen.Int[0, 2],
            Gen.Long[0, 5],
            Gen.Int[0, 2],
            (currentToken, currentIndex, presentedToken, presentedIndex) =>
                (currentToken, currentIndex, presentedToken, presentedIndex))
            .Sample(
                c =>
                {
                    Guid[] ids = [Guid.Empty, Guid.Parse("11111111-1111-1111-1111-111111111111"), Guid.Parse("22222222-2222-2222-2222-222222222222")];

                    bool accepted = FencingPolicy.Accept(c.currentToken, ids[c.currentIndex], c.presentedToken, ids[c.presentedIndex]);

                    Assert.Equal(c.currentToken == c.presentedToken && c.currentIndex == c.presentedIndex, accepted);
                },
                iter: Iterations);
    }
}
