using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PublishStatusMachine"/> and <see cref="HoldReason"/>.</summary>
public sealed class PublishStatusMachineTests
{
    private const PublishStatus Held = PublishStatus.Held;
    private const PublishStatus Scheduled = PublishStatus.Scheduled;
    private const PublishStatus Preparing = PublishStatus.Preparing;
    private const PublishStatus Publishing = PublishStatus.Publishing;
    private const PublishStatus Unknown = PublishStatus.PublishingOutcomeUnknown;
    private const PublishStatus Failed = PublishStatus.Failed;

    private static readonly (PublishStatus From, PublishEvent Event, PublishStatus To)[] s_table =
    [
        (Held, PublishEvent.Resume, Scheduled),
        (Held, PublishEvent.Cancel, PublishStatus.Cancelled),
        (Scheduled, PublishEvent.ClaimForPreparation, Preparing),
        (Scheduled, PublishEvent.ClaimForPublish, Preparing),
        (Scheduled, PublishEvent.Hold, Held),
        (Scheduled, PublishEvent.Cancel, PublishStatus.Cancelled),
        (Preparing, PublishEvent.ContainerReady, Scheduled),
        (Preparing, PublishEvent.PublishStarted, Publishing),
        (Preparing, PublishEvent.LeaseExpiredReRunSafe, Scheduled),
        (Publishing, PublishEvent.LeaseExpiredOutcomeUnknown, Unknown),
        (Preparing, PublishEvent.PermanentFailure, Failed),
        (Preparing, PublishEvent.Hold, Held),
        (Preparing, PublishEvent.Invalidated, Held),
        (Publishing, PublishEvent.RemoteIdConfirmed, PublishStatus.Published),
        (Publishing, PublishEvent.PermanentFailure, Failed),
        (Publishing, PublishEvent.Uncertain, Unknown),
        (Unknown, PublishEvent.ReconcileMatched, PublishStatus.Published),
        (Unknown, PublishEvent.ReconcileNoMatch, Scheduled),
        (Unknown, PublishEvent.OwnerResolvedPublished, PublishStatus.Published),
        (Unknown, PublishEvent.OwnerResolvedNotPublished, PublishStatus.Cancelled),
        (Failed, PublishEvent.OwnerRetry, Scheduled),
        (Failed, PublishEvent.Cancel, PublishStatus.Cancelled),
        (Preparing, PublishEvent.PreparationRetry, Scheduled),
        (Preparing, PublishEvent.PreparationRetriesExhausted, Held),
        (Publishing, PublishEvent.PublicationRefusedRetry, Scheduled),
        (Publishing, PublishEvent.PublicationRetriesExhausted, Held),
    ];

    /// <summary>Every row of the design's publish status transition table.</summary>
    public static TheoryData<PublishStatus, PublishEvent, PublishStatus> TableRows
    {
        get
        {
            var data = new TheoryData<PublishStatus, PublishEvent, PublishStatus>();
            foreach ((PublishStatus from, PublishEvent publishEvent, PublishStatus to) in s_table)
            {
                data.Add(from, publishEvent, to);
            }

            return data;
        }
    }

    /// <summary>Every status and event pair.</summary>
    public static TheoryData<PublishStatus, PublishEvent> AllPairs
    {
        get
        {
            var data = new TheoryData<PublishStatus, PublishEvent>();
            foreach (PublishStatus status in Enum.GetValues<PublishStatus>())
            {
                foreach (PublishEvent publishEvent in Enum.GetValues<PublishEvent>())
                {
                    data.Add(status, publishEvent);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(TableRows))]
    public void Apply_TableRow_ReturnsTableStatus(PublishStatus from, PublishEvent publishEvent, PublishStatus expected)
    {
        PublishTransitionResult result = PublishStatusMachine.Apply(from, publishEvent);

        Assert.True(result.IsAllowed);
        Assert.Equal(expected, result.NewStatus);
        Assert.Null(result.RejectionMessage);
    }

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void Apply_EveryStatusEventPair_AllowsExactlyTheTableRows(PublishStatus from, PublishEvent publishEvent)
    {
        PublishStatus? expected = ExpectedFromTable(from, publishEvent);

        PublishTransitionResult result = PublishStatusMachine.Apply(from, publishEvent);

        Assert.Equal(expected, result.NewStatus);
        Assert.Equal(expected.HasValue, result.IsAllowed);
    }

    [Fact]
    public void Apply_TableRows_HasTwentySixDistinctRows()
    {
        var pairs = s_table.Select(row => (row.From, row.Event)).ToList();

        Assert.Equal(26, pairs.Count);
        Assert.Equal(pairs.Count, pairs.Distinct().Count());
    }

    [Theory]
    [InlineData(PublishEvent.PreparationRetry, PublishStatus.Preparing, PublishStatus.Scheduled)]
    [InlineData(PublishEvent.PreparationRetriesExhausted, PublishStatus.Preparing, PublishStatus.Held)]
    [InlineData(PublishEvent.PublicationRefusedRetry, PublishStatus.Publishing, PublishStatus.Scheduled)]
    [InlineData(PublishEvent.PublicationRetriesExhausted, PublishStatus.Publishing, PublishStatus.Held)]
    public void Apply_RetryEvent_IsAcceptedOnlyFromItsOwnStatus(PublishEvent publishEvent, PublishStatus allowedFrom, PublishStatus expected)
    {
        foreach (PublishStatus status in Enum.GetValues<PublishStatus>())
        {
            PublishTransitionResult result = PublishStatusMachine.Apply(status, publishEvent);

            Assert.Equal(status == allowedFrom, result.IsAllowed);
            if (result.IsAllowed)
            {
                Assert.Equal(expected, result.NewStatus);
            }
        }
    }

    [Fact]
    public void Apply_OutcomeUnknown_RejectsEveryRetryAndClaimEvent()
    {
        PublishEvent[] retryAndClaimEvents =
        [
            PublishEvent.PreparationRetry,
            PublishEvent.PublicationRefusedRetry,
            PublishEvent.PreparationRetriesExhausted,
            PublishEvent.PublicationRetriesExhausted,
            PublishEvent.ClaimForPreparation,
            PublishEvent.ClaimForPublish,
            PublishEvent.PublishStarted,
            PublishEvent.ContainerReady,
            PublishEvent.LeaseExpiredReRunSafe,
            PublishEvent.OwnerRetry,
            PublishEvent.Resume,
            PublishEvent.Hold,
        ];

        foreach (PublishEvent publishEvent in retryAndClaimEvents)
        {
            Assert.False(PublishStatusMachine.Apply(Unknown, publishEvent).IsAllowed);
        }
    }

    [Fact]
    public void PublishEvent_Values_ArePinnedAndNewEventsAppendedAfterOwnerRetry()
    {
        var expected = new Dictionary<PublishEvent, int>
        {
            [PublishEvent.Resume] = 0,
            [PublishEvent.ClaimForPreparation] = 1,
            [PublishEvent.ClaimForPublish] = 2,
            [PublishEvent.Hold] = 3,
            [PublishEvent.Cancel] = 4,
            [PublishEvent.ContainerReady] = 5,
            [PublishEvent.PublishStarted] = 6,
            [PublishEvent.LeaseExpiredReRunSafe] = 7,
            [PublishEvent.LeaseExpiredOutcomeUnknown] = 8,
            [PublishEvent.PermanentFailure] = 9,
            [PublishEvent.Invalidated] = 10,
            [PublishEvent.RemoteIdConfirmed] = 11,
            [PublishEvent.Uncertain] = 12,
            [PublishEvent.ReconcileMatched] = 13,
            [PublishEvent.ReconcileNoMatch] = 14,
            [PublishEvent.OwnerResolvedPublished] = 15,
            [PublishEvent.OwnerResolvedNotPublished] = 16,
            [PublishEvent.OwnerRetry] = 17,
            [PublishEvent.PreparationRetry] = 18,
            [PublishEvent.PublicationRefusedRetry] = 19,
            [PublishEvent.PreparationRetriesExhausted] = 20,
            [PublishEvent.PublicationRetriesExhausted] = 21,
        };

        Assert.Equal(expected.Count, Enum.GetValues<PublishEvent>().Length);
        foreach ((PublishEvent publishEvent, int value) in expected)
        {
            Assert.Equal(value, (int)publishEvent);
        }
    }

    [Fact]
    public void ImpliedHoldReason_EveryEvent_IsRetriesExhaustedOnlyForTheTwoExhaustedEvents()
    {
        foreach (PublishEvent publishEvent in Enum.GetValues<PublishEvent>())
        {
            HoldReason? reason = PublishStatusMachine.ImpliedHoldReason(publishEvent);

            if (publishEvent is PublishEvent.PreparationRetriesExhausted or PublishEvent.PublicationRetriesExhausted)
            {
                Assert.Equal(HoldReason.RetriesExhausted, reason);
            }
            else
            {
                Assert.Null(reason);
            }
        }
    }

    [Fact]
    public void Apply_HeldAfterRetriesExhausted_LeavesOnlyThroughTheOwnersResumeOrCancel()
    {
        foreach (PublishEvent publishEvent in Enum.GetValues<PublishEvent>())
        {
            PublishTransitionResult result = PublishStatusMachine.Apply(Held, publishEvent);

            Assert.Equal(publishEvent is PublishEvent.Resume or PublishEvent.Cancel, result.IsAllowed);
        }
    }

    [Theory]
    [InlineData(PublishStatus.Published)]
    [InlineData(PublishStatus.Cancelled)]
    public void Apply_TerminalStatus_RejectsEveryEvent(PublishStatus terminal)
    {
        foreach (PublishEvent publishEvent in Enum.GetValues<PublishEvent>())
        {
            Assert.False(PublishStatusMachine.Apply(terminal, publishEvent).IsAllowed);
        }
    }

    [Fact]
    public void Apply_IllegalTransition_RejectionNamesStatusAndEvent()
    {
        PublishTransitionResult result = PublishStatusMachine.Apply(PublishStatus.Published, PublishEvent.PublishStarted);

        Assert.False(result.IsAllowed);
        Assert.Null(result.NewStatus);
        Assert.Equal(PublishStatus.Published, result.From);
        Assert.Equal(PublishEvent.PublishStarted, result.Event);
        Assert.Contains("Published", result.RejectionMessage, StringComparison.Ordinal);
        Assert.Contains("PublishStarted", result.RejectionMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_UncertainOutcome_NeverReachesFailed()
    {
        Assert.Equal(Unknown, PublishStatusMachine.Apply(Publishing, PublishEvent.Uncertain).NewStatus);
        Assert.Equal(Unknown, PublishStatusMachine.Apply(Publishing, PublishEvent.LeaseExpiredOutcomeUnknown).NewStatus);
    }

    [Fact]
    public void Apply_UndefinedEnumValues_AreRejected()
    {
        Assert.False(PublishStatusMachine.Apply((PublishStatus)99, PublishEvent.Hold).IsAllowed);
        Assert.False(PublishStatusMachine.Apply(Scheduled, (PublishEvent)99).IsAllowed);
    }

    [Fact]
    public void HoldReason_Values_ArePinned()
    {
        var expected = new Dictionary<HoldReason, int>
        {
            [HoldReason.PublishingDisabled] = 0,
            [HoldReason.ConnectionNeedsRenewal] = 1,
            [HoldReason.QuotaExhausted] = 2,
            [HoldReason.QuotaReadFailed] = 3,
            [HoldReason.MissedPost] = 4,
            [HoldReason.StaleContent] = 5,
            [HoldReason.ImageChecksumMismatch] = 6,
            [HoldReason.ApprovalInvalidated] = 7,
            [HoldReason.OwnerDisconnected] = 8,
            [HoldReason.RetriesExhausted] = 9,
        };

        Assert.Equal(expected.Count, Enum.GetValues<HoldReason>().Length);
        foreach ((HoldReason reason, int value) in expected)
        {
            Assert.Equal(value, (int)reason);
        }
    }

    private static PublishStatus? ExpectedFromTable(PublishStatus from, PublishEvent publishEvent)
    {
        foreach ((PublishStatus rowFrom, PublishEvent rowEvent, PublishStatus rowTo) in s_table)
        {
            if (rowFrom == from && rowEvent == publishEvent)
            {
                return rowTo;
            }
        }

        return null;
    }
}
