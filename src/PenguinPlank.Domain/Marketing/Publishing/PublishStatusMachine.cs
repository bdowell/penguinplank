namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The publish status transition table. It has no clock: the caller applies <see cref="PublishEvent.PublishStarted"/> only
/// after the publication eligibility check and <see cref="PublishEvent.ClaimForPreparation"/> only after the container
/// preparation check. <see cref="PublishStatus.Published"/> and <see cref="PublishStatus.Cancelled"/> are terminal and
/// reject every event.
/// </summary>
/// <remarks>
/// A job in <see cref="PublishStatus.PublishingOutcomeUnknown"/> leaves it only through
/// <see cref="PublishEvent.ReconcileMatched"/>, <see cref="PublishEvent.ReconcileNoMatch"/> (which the caller applies
/// only when <see cref="RepeatAttemptPolicy"/> allowed the repeat), <see cref="PublishEvent.OwnerResolvedPublished"/>
/// or <see cref="PublishEvent.OwnerResolvedNotPublished"/>; no retry event applies to it. Lease expiry is never a
/// substitute for a known failure: an ordinary refusal uses <see cref="PublishEvent.PreparationRetry"/>,
/// <see cref="PublishEvent.PublicationRefusedRetry"/> or the matching retries-exhausted event.
/// </remarks>
public static class PublishStatusMachine
{
    /// <summary>
    /// Gets the hold reason an event implies, or <see langword="null"/> when the event does not decide one. The two
    /// retries-exhausted events imply <see cref="HoldReason.RetriesExhausted"/>; the other hold reasons are decided by
    /// the caller. A held job does not resume automatically: only the Owner's <see cref="PublishEvent.Resume"/> moves it.
    /// </summary>
    /// <param name="publishEvent">The event.</param>
    /// <returns>The implied hold reason, or <see langword="null"/>.</returns>
    public static HoldReason? ImpliedHoldReason(PublishEvent publishEvent) =>
        publishEvent is PublishEvent.PreparationRetriesExhausted or PublishEvent.PublicationRetriesExhausted
            ? HoldReason.RetriesExhausted
            : null;

    /// <summary>Applies an event to a status.</summary>
    /// <param name="current">The current status.</param>
    /// <param name="publishEvent">The event to apply.</param>
    /// <returns>The new status, or a rejection naming the illegal transition.</returns>
    public static PublishTransitionResult Apply(PublishStatus current, PublishEvent publishEvent)
    {
        PublishStatus? next = Next(current, publishEvent);
        return next is { } status
            ? PublishTransitionResult.Allowed(current, publishEvent, status)
            : PublishTransitionResult.Rejected(current, publishEvent);
    }

    private static PublishStatus? Next(PublishStatus current, PublishEvent publishEvent) =>
        (current, publishEvent) switch
        {
            (PublishStatus.Held, PublishEvent.Resume) => PublishStatus.Scheduled,
            (PublishStatus.Held, PublishEvent.Cancel) => PublishStatus.Cancelled,

            (PublishStatus.Scheduled, PublishEvent.ClaimForPreparation) => PublishStatus.Preparing,
            (PublishStatus.Scheduled, PublishEvent.ClaimForPublish) => PublishStatus.Preparing,
            (PublishStatus.Scheduled, PublishEvent.Hold) => PublishStatus.Held,
            (PublishStatus.Scheduled, PublishEvent.Cancel) => PublishStatus.Cancelled,

            (PublishStatus.Preparing, PublishEvent.ContainerReady) => PublishStatus.Scheduled,
            (PublishStatus.Preparing, PublishEvent.PublishStarted) => PublishStatus.Publishing,
            (PublishStatus.Preparing, PublishEvent.LeaseExpiredReRunSafe) => PublishStatus.Scheduled,
            (PublishStatus.Preparing, PublishEvent.PermanentFailure) => PublishStatus.Failed,
            (PublishStatus.Preparing, PublishEvent.Hold) => PublishStatus.Held,
            (PublishStatus.Preparing, PublishEvent.Invalidated) => PublishStatus.Held,
            (PublishStatus.Preparing, PublishEvent.PreparationRetry) => PublishStatus.Scheduled,
            (PublishStatus.Preparing, PublishEvent.PreparationRetriesExhausted) => PublishStatus.Held,

            (PublishStatus.Publishing, PublishEvent.LeaseExpiredOutcomeUnknown) => PublishStatus.PublishingOutcomeUnknown,
            (PublishStatus.Publishing, PublishEvent.RemoteIdConfirmed) => PublishStatus.Published,
            (PublishStatus.Publishing, PublishEvent.PermanentFailure) => PublishStatus.Failed,
            (PublishStatus.Publishing, PublishEvent.Uncertain) => PublishStatus.PublishingOutcomeUnknown,
            (PublishStatus.Publishing, PublishEvent.PublicationRefusedRetry) => PublishStatus.Scheduled,
            (PublishStatus.Publishing, PublishEvent.PublicationRetriesExhausted) => PublishStatus.Held,

            (PublishStatus.PublishingOutcomeUnknown, PublishEvent.ReconcileMatched) => PublishStatus.Published,
            (PublishStatus.PublishingOutcomeUnknown, PublishEvent.ReconcileNoMatch) => PublishStatus.Scheduled,
            (PublishStatus.PublishingOutcomeUnknown, PublishEvent.OwnerResolvedPublished) => PublishStatus.Published,
            (PublishStatus.PublishingOutcomeUnknown, PublishEvent.OwnerResolvedNotPublished) => PublishStatus.Cancelled,

            (PublishStatus.Failed, PublishEvent.OwnerRetry) => PublishStatus.Scheduled,
            (PublishStatus.Failed, PublishEvent.Cancel) => PublishStatus.Cancelled,

            _ => null,
        };
}
