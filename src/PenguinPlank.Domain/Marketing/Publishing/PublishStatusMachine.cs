namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The publish status transition table. It has no clock: the caller applies <see cref="PublishEvent.PublishStarted"/> only
/// after the publication eligibility check and <see cref="PublishEvent.ClaimForPreparation"/> only after the container
/// preparation check. <see cref="PublishStatus.Published"/> and <see cref="PublishStatus.Cancelled"/> are terminal and
/// reject every event.
/// </summary>
public static class PublishStatusMachine
{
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

            (PublishStatus.Publishing, PublishEvent.LeaseExpiredOutcomeUnknown) => PublishStatus.PublishingOutcomeUnknown,
            (PublishStatus.Publishing, PublishEvent.RemoteIdConfirmed) => PublishStatus.Published,
            (PublishStatus.Publishing, PublishEvent.PermanentFailure) => PublishStatus.Failed,
            (PublishStatus.Publishing, PublishEvent.Uncertain) => PublishStatus.PublishingOutcomeUnknown,

            (PublishStatus.PublishingOutcomeUnknown, PublishEvent.ReconcileMatched) => PublishStatus.Published,
            (PublishStatus.PublishingOutcomeUnknown, PublishEvent.ReconcileNoMatch) => PublishStatus.Scheduled,
            (PublishStatus.PublishingOutcomeUnknown, PublishEvent.OwnerResolvedPublished) => PublishStatus.Published,
            (PublishStatus.PublishingOutcomeUnknown, PublishEvent.OwnerResolvedNotPublished) => PublishStatus.Cancelled,

            (PublishStatus.Failed, PublishEvent.OwnerRetry) => PublishStatus.Scheduled,
            (PublishStatus.Failed, PublishEvent.Cancel) => PublishStatus.Cancelled,

            _ => null,
        };
}
