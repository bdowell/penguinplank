using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Domain.Sales;

/// <summary>What a sale needs to know about the Event it names.</summary>
/// <param name="Status">The Event's lifecycle status.</param>
/// <param name="EventLocationId">The Event's Location, or <see langword="null"/> when it has none.</param>
public sealed record SaleEventFacts(EventStatus Status, Guid? EventLocationId);

/// <summary>
/// Decides which Location a sale consumes stock from, and refuses a sale against a closed Event
/// (requirements 9.3, 9.4, 12.10).
/// </summary>
public static class SaleSourcePolicy
{
    /// <summary>
    /// Resolves the Location to sell from. A named Event always wins and supplies its own Event Location. Without an
    /// Event, the stated Location is used.
    /// </summary>
    /// <param name="namedEventId">The Event the sale names, or <see langword="null"/>.</param>
    /// <param name="namedEvent">The facts of the named Event, or <see langword="null"/> when it does not exist.</param>
    /// <param name="statedLocationId">The Location the caller stated, or <see langword="null"/>.</param>
    /// <param name="statedLocationEventStatus">
    /// The status of the Event that owns the stated Location when it is an Event Location; otherwise
    /// <see langword="null"/>.
    /// </param>
    /// <returns>
    /// The Location identifier, or <see cref="ErrorCode.Validation"/>, <see cref="ErrorCode.NotFound"/>, or
    /// <see cref="ErrorCode.EventClosed"/>.
    /// </returns>
    public static Result<Guid> ResolveSourceLocation(
        Guid? namedEventId,
        SaleEventFacts? namedEvent,
        Guid? statedLocationId,
        EventStatus? statedLocationEventStatus)
    {
        if (namedEventId is Guid eventId)
        {
            if (eventId == Guid.Empty)
            {
                return Result.Failure<Guid>(ErrorCode.Validation, "The event identifier is not valid.");
            }

            if (namedEvent is null)
            {
                return Result.Failure<Guid>(ErrorCode.NotFound, "The event does not exist.");
            }

            if (namedEvent.Status == EventStatus.Closed)
            {
                return Result.Failure<Guid>(ErrorCode.EventClosed, "The event is closed and accepts no new sales.");
            }

            return namedEvent.EventLocationId is Guid eventLocationId
                ? Result.Success(eventLocationId)
                : Result.Failure<Guid>(ErrorCode.NotFound, "The event has no location to sell from.");
        }

        if (statedLocationId is not Guid locationId || locationId == Guid.Empty)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "A location is required when the sale names no event.");
        }

        return statedLocationEventStatus == EventStatus.Closed
            ? Result.Failure<Guid>(ErrorCode.EventClosed, "The event is closed and accepts no new sales.")
            : Result.Success(locationId);
    }
}
