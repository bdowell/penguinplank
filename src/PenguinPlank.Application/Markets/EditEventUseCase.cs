using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>The inputs of an Event edit. The edit replaces every editable field.</summary>
/// <param name="EventId">The Event being edited.</param>
/// <param name="ExpectedVersion">The raw <c>If-Match</c> value the edit must match.</param>
/// <param name="Details">The replacement details.</param>
public sealed record EditEventRequest(Guid EventId, string? ExpectedVersion, EventDetailsDraft Details);

/// <summary>
/// Edits an Event for an Owner under the caller's row-version token (requirements 6.2, 6.5, 6.7, 15.4).
/// </summary>
/// <remarks>
/// An edit replaces every editable field, including the fees, so it is Owner only: a Staff edit could not carry
/// the Owner-only fees it never read. The status is not an editable field; it changes only through
/// <see cref="ChangeEventStatusUseCase"/>. The public description's publication state is left unchanged.
/// </remarks>
public sealed class EditEventUseCase
{
    private readonly IEventStore _eventStore;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="eventStore">The persistence boundary.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public EditEventUseCase(IEventStore eventStore, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(eventStore);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _eventStore = eventStore;
        _timeProvider = timeProvider;
    }

    /// <summary>Edits an Event.</summary>
    /// <param name="request">The edit inputs and the version they must match.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new row version, or a typed failure: <see cref="ErrorCode.Forbidden"/>, <see cref="ErrorCode.Validation"/>,
    /// <see cref="ErrorCode.NotFound"/>, or <see cref="ErrorCode.StaleVersion"/> for a stale or unreadable token.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<byte[]>> EditAsync(
        EditEventRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request.Details);

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<byte[]>(ErrorCode.Forbidden, "Only an Owner can edit an event.");
        }

        Result<EventDetails> details = EventDetailsPolicy.Resolve(request.Details);
        if (details.IsFailure)
        {
            return Result.Failure<byte[]>(details.Error);
        }

        if (!ETag.TryParse(request.ExpectedVersion, out byte[] expectedRowVersion))
        {
            return EventVersionFailures.Stale<byte[]>();
        }

        var record = new EventEditRecord
        {
            EventId = request.EventId,
            Details = details.Value,
            UpdatedAtUtc = _timeProvider.GetUtcNow(),
        };

        return await _eventStore
            .SaveEditAsync(record, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>The shared stale-version failure of the Event commands.</summary>
internal static class EventVersionFailures
{
    /// <summary>Builds the failure returned for a stale or unreadable <c>If-Match</c> token.</summary>
    /// <typeparam name="T">The value type of the failed result.</typeparam>
    /// <returns>A <see cref="ErrorCode.StaleVersion"/> failure.</returns>
    public static Result<T> Stale<T>() =>
        Result.Failure<T>(
            ErrorCode.StaleVersion,
            "The record was changed by someone else since you loaded it. "
                + "Refresh to see the latest version and reapply your changes.");
}
