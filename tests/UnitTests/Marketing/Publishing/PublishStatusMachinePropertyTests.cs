using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 24: Publish status machine**
/// <para>
/// The invariants of <see cref="PublishStatusMachine"/> hold for any status and any random event sequence: Published and
/// Cancelled are terminal; only defined statuses are produced; PublishingOutcomeUnknown is left only by a
/// reconciliation or Owner-resolution event, so an unknown outcome never leads to a second publish without
/// reconciliation; Publishing is entered only from Preparing by PublishStarted; the machine is deterministic and has no
/// clock; and every walk that reaches Published passes through Publishing.
/// </para>
/// Validates: Requirements 5.6, 5.7, 12.9, 14.6, 17.11
/// </summary>
public sealed class PublishStatusMachinePropertyTests
{
    private const int Iterations = 1000;
    private const int MaximumWalkLength = 40;

    private static readonly PublishStatus[] s_terminalStatuses = [PublishStatus.Published, PublishStatus.Cancelled];

    private static readonly PublishEvent[] s_reconciliationEvents =
    [
        PublishEvent.ReconcileMatched,
        PublishEvent.ReconcileNoMatch,
        PublishEvent.OwnerResolvedPublished,
        PublishEvent.OwnerResolvedNotPublished,
    ];

    private static readonly Gen<PublishStatus> s_genStatus = Gen.Enum<PublishStatus>();

    private static readonly Gen<PublishEvent> s_genEvent = Gen.Enum<PublishEvent>();

    private static readonly Gen<PublishStatus> s_genTerminalStatus = Gen.OneOfConst(s_terminalStatuses);

    private static readonly Gen<PublishStatus> s_genInitialStatus = Gen.OneOfConst(PublishStatus.Scheduled, PublishStatus.Held);

    private static readonly Gen<List<PublishEvent>> s_genEvents = s_genEvent.List[0, MaximumWalkLength];

    [Fact]
    public void Apply_TerminalStatusAndAnyEvent_IsRejected()
    {
        Gen.Select(s_genTerminalStatus, s_genEvent).Sample(
            sample =>
            {
                PublishTransitionResult result = PublishStatusMachine.Apply(sample.Item1, sample.Item2);

                return !result.IsAllowed
                    && result.NewStatus is null
                    && result.From == sample.Item1
                    && result.Event == sample.Item2
                    && result.RejectionMessage is not null;
            },
            iter: Iterations);
    }

    [Fact]
    public void Apply_RandomSequenceFromAnyStatus_StaysDefinedAndNeverLeavesTerminalState()
    {
        Gen.Select(s_genStatus, s_genEvents).Sample(
            sample =>
            {
                PublishStatus current = sample.Item1;
                foreach (PublishEvent publishEvent in sample.Item2)
                {
                    PublishTransitionResult result = PublishStatusMachine.Apply(current, publishEvent);
                    PublishStatus next = result.NewStatus ?? current;

                    if (!Enum.IsDefined(next))
                    {
                        return false;
                    }

                    if (s_terminalStatuses.Contains(current) && (result.IsAllowed || next != current))
                    {
                        return false;
                    }

                    current = next;
                }

                return true;
            },
            iter: Iterations);
    }

    [Fact]
    public void Apply_OutcomeUnknownAndAnyEvent_IsAllowedOnlyForReconciliationEvents()
    {
        Gen.Select(Gen.Const(PublishStatus.PublishingOutcomeUnknown), s_genEvent).Sample(
            sample =>
            {
                PublishTransitionResult result = PublishStatusMachine.Apply(sample.Item1, sample.Item2);
                bool isReconciliation = s_reconciliationEvents.Contains(sample.Item2);

                // A claim, publish start, retry or any other event can never take an unknown outcome back towards a publish.
                return result.IsAllowed
                    ? isReconciliation && result.NewStatus != PublishStatus.PublishingOutcomeUnknown
                    : !isReconciliation;
            },
            iter: Iterations);
    }

    [Fact]
    public void Apply_RandomSequence_LeavesOutcomeUnknownOnlyThroughReconciliationAndNeverEntersPublishingFromIt()
    {
        Gen.Select(s_genStatus, s_genEvents).Sample(
            sample =>
            {
                PublishStatus current = sample.Item1;
                foreach (PublishEvent publishEvent in sample.Item2)
                {
                    PublishTransitionResult result = PublishStatusMachine.Apply(current, publishEvent);
                    if (result.NewStatus is not { } next)
                    {
                        continue;
                    }

                    bool leftOutcomeUnknown = current == PublishStatus.PublishingOutcomeUnknown
                        && next != PublishStatus.PublishingOutcomeUnknown;
                    if (leftOutcomeUnknown
                        && (!s_reconciliationEvents.Contains(publishEvent) || next == PublishStatus.Publishing))
                    {
                        return false;
                    }

                    current = next;
                }

                return true;
            },
            iter: Iterations);
    }

    [Fact]
    public void Apply_AnyStatusAndEvent_EntersPublishingOnlyFromPreparingByPublishStarted()
    {
        Gen.Select(s_genStatus, s_genEvent).Sample(
            sample =>
            {
                PublishTransitionResult result = PublishStatusMachine.Apply(sample.Item1, sample.Item2);
                if (result.NewStatus != PublishStatus.Publishing)
                {
                    return true;
                }

                return sample.Item1 == PublishStatus.Preparing
                    && sample.Item2 == PublishEvent.PublishStarted;
            },
            iter: Iterations);
    }

    [Fact]
    public void Apply_ClaimEventsFromAnyStatus_NeverReachPublishingDirectly()
    {
        Gen.Select(s_genStatus, Gen.OneOfConst(PublishEvent.ClaimForPreparation, PublishEvent.ClaimForPublish)).Sample(
            sample =>
            {
                PublishTransitionResult result = PublishStatusMachine.Apply(sample.Item1, sample.Item2);

                return result.NewStatus != PublishStatus.Publishing && result.NewStatus != PublishStatus.Published;
            },
            iter: Iterations);
    }

    [Fact]
    public void Apply_SameInputTwice_ReturnsEqualResultAndIsConsistent()
    {
        Gen.Select(s_genStatus, s_genEvent).Sample(
            sample =>
            {
                PublishTransitionResult first = PublishStatusMachine.Apply(sample.Item1, sample.Item2);
                PublishTransitionResult second = PublishStatusMachine.Apply(sample.Item1, sample.Item2);

                return first == second
                    && first.From == sample.Item1
                    && first.Event == sample.Item2
                    && first.IsAllowed == first.NewStatus.HasValue
                    && (first.RejectionMessage is null) == first.IsAllowed;
            },
            iter: Iterations);
    }

    [Fact]
    public void Apply_SequenceReplayed_ProducesSameStatuses()
    {
        Gen.Select(s_genStatus, s_genEvents).Sample(
            sample =>
            {
                IReadOnlyList<PublishStatus> first = Walk(sample.Item1, sample.Item2);
                IReadOnlyList<PublishStatus> second = Walk(sample.Item1, sample.Item2);

                return first.SequenceEqual(second);
            },
            iter: Iterations);
    }

    [Fact]
    public void Apply_WalkFromInitialStatus_ReachesPublishedOnlyThroughPublishing()
    {
        Gen.Select(s_genInitialStatus, s_genEvents).Sample(
            sample =>
            {
                IReadOnlyList<PublishStatus> path = Walk(sample.Item1, sample.Item2);
                int published = path.ToList().IndexOf(PublishStatus.Published);

                return published < 0 || path.Take(published).Contains(PublishStatus.Publishing);
            },
            iter: Iterations);
    }

    [Fact]
    public void Apply_RandomSequence_LeavesPublishingOnlyThroughKnownOutcomeEvents()
    {
        // Publishing may return to Scheduled only by a confirmed refusal retry and may be Held only by an exhausted
        // budget; lease expiry never stands in for an ordinary failure, and no retry event is accepted from an unknown outcome.
        Gen.Select(s_genStatus, s_genEvents).Sample(
            sample =>
            {
                PublishStatus current = sample.Item1;
                foreach (PublishEvent publishEvent in sample.Item2)
                {
                    PublishTransitionResult result = PublishStatusMachine.Apply(current, publishEvent);
                    if (result.NewStatus is not { } next)
                    {
                        continue;
                    }

                    if (current == PublishStatus.Publishing && next == PublishStatus.Scheduled
                        && publishEvent != PublishEvent.PublicationRefusedRetry)
                    {
                        return false;
                    }

                    if (current == PublishStatus.Publishing && next == PublishStatus.Held
                        && publishEvent != PublishEvent.PublicationRetriesExhausted)
                    {
                        return false;
                    }

                    if (current == PublishStatus.PublishingOutcomeUnknown && next == PublishStatus.Scheduled
                        && publishEvent != PublishEvent.ReconcileNoMatch)
                    {
                        return false;
                    }

                    current = next;
                }

                return true;
            },
            iter: Iterations);
    }

    [Fact]
    public void Apply_RetryEventsFromAnyStatus_AreAcceptedOnlyFromPreparingOrPublishing()
    {
        Gen.Select(
                s_genStatus,
                Gen.OneOfConst(
                    PublishEvent.PreparationRetry,
                    PublishEvent.PublicationRefusedRetry,
                    PublishEvent.PreparationRetriesExhausted,
                    PublishEvent.PublicationRetriesExhausted))
            .Sample(
                sample =>
                {
                    PublishTransitionResult result = PublishStatusMachine.Apply(sample.Item1, sample.Item2);
                    bool preparationEvent = sample.Item2 is PublishEvent.PreparationRetry or PublishEvent.PreparationRetriesExhausted;
                    PublishStatus owner = preparationEvent ? PublishStatus.Preparing : PublishStatus.Publishing;

                    return result.IsAllowed == (sample.Item1 == owner)
                        && (!result.IsAllowed || result.NewStatus is PublishStatus.Scheduled or PublishStatus.Held);
                },
                iter: Iterations);
    }

    private static List<PublishStatus> Walk(PublishStatus start, IEnumerable<PublishEvent> events)
    {
        List<PublishStatus> path = [start];
        PublishStatus current = start;
        foreach (PublishEvent publishEvent in events)
        {
            current = PublishStatusMachine.Apply(current, publishEvent).NewStatus ?? current;
            path.Add(current);
        }

        return path;
    }
}
