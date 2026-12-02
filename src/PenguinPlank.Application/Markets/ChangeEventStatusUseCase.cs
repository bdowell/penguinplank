using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>The inputs of an Event status change.</summary>
/// <param name="EventId">The Event whose status changes.</param>
/// <param name="ExpectedVersion">The raw <c>If-Match</c> value the change must match.</param>
/// <param name="Status">The requested status name.</param>
public sealed record ChangeEventStatusRequest(Guid EventId, string? ExpectedVersion, string? Status);

/// <summary>
/// Moves an Event to a new status, allowing only the legal transitions of
/// <see cref="EventStatusTransitionPolicy"/> (requirements 6.6, 6.7, 15.4).
/// </summary>
/// <remarks>
/// Staff and Owner may change a status, because an Event is started and closed out at the market. The stored
/// version is compared with the caller's token before the transition is judged, so a stale caller always gets
/// <see cref="ErrorCode.StaleVersion"/> rather than a transition verdict about newer state. An illegal
/// transition writes nothing and leaves the Event unchanged. A request for Canceled is handed to
/// <see cref="CancelEventUseCase"/>, which releases the allocations and requires any stock at the Event Location to
/// be returned first (requirements 8.9, 8.10); every other status change only sets the status.
/// </remarks>
public sealed class ChangeEventStatusUseCase
{
    private readonly IEventStore _eventStore;
    private readonly CancelEventUseCase _cancelEvent;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="eventStore">The persistence boundary.</param>
    /// <param name="cancelEvent">Applies the cancellation rules to a request for the Canceled status.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public ChangeEventStatusUseCase(IEventStore eventStore, CancelEventUseCase cancelEvent, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(eventStore);
        ArgumentNullException.ThrowIfNull(cancelEvent);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _eventStore = eventStore;
        _cancelEvent = cancelEvent;
        _timeProvider = timeProvider;
    }

    /// <summary>Changes an Event's status.</summary>
    /// <param name="request">The change inputs and the version they must match.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new row version, or a typed failure: <see cref="ErrorCode.Validation"/> for an unknown status,
    /// <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.StaleVersion"/>, or
    /// <see cref="ErrorCode.IllegalStateTransition"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<byte[]>> ChangeAsync(
        ChangeEventStatusRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (!EventStatusNames.TryParse(request.Status, out EventStatus requested))
        {
            return Result.Failure<byte[]>(
                ErrorCode.Validation,
                $"'{request.Status}' is not a recognized event status. Expected one of: "
                    + string.Join(", ", Enum.GetNames<EventStatus>()) + ".");
        }

        if (!ETag.TryParse(request.ExpectedVersion, out byte[] expectedRowVersion))
        {
            return EventVersionFailures.Stale<byte[]>();
        }

        // Canceling carries its own rules (release allocations, return stock first), so it never takes the plain path.
        if (requested == EventStatus.Canceled)
        {
            return await _cancelEvent
                .CancelForStatusChangeAsync(request.EventId, expectedRowVersion, cancellationToken)
                .ConfigureAwait(false);
        }

        EventStatusSnapshot? snapshot = await _eventStore
            .GetStatusSnapshotAsync(request.EventId, cancellationToken)
            .ConfigureAwait(false);
        if (snapshot is null)
        {
            return Result.Failure<byte[]>(ErrorCode.NotFound, "The event does not exist.");
        }

        if (!ETag.Matches(snapshot.RowVersion, expectedRowVersion))
        {
            return EventVersionFailures.Stale<byte[]>();
        }

        Result transition = EventStatusTransitionPolicy.ValidateTransition(snapshot.Status, requested);
        if (transition.IsFailure)
        {
            return Result.Failure<byte[]>(transition.Error);
        }

        var record = new EventStatusChangeRecord
        {
            EventId = request.EventId,
            Status = requested,
            UpdatedAtUtc = _timeProvider.GetUtcNow(),
        };

        return await _eventStore
            .SaveStatusAsync(record, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
    }
}
