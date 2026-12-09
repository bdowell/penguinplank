using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Domain.Production;

/// <summary>An Event a stock batch can be prepared for.</summary>
/// <param name="EventId">The Event.</param>
/// <param name="Name">The Event name.</param>
/// <param name="LocalDate">The Event's start date in its own timezone.</param>
/// <param name="Status">The stored Event status.</param>
public sealed record BatchEventFacts(Guid EventId, string Name, DateOnly LocalDate, string? Status);

/// <summary>Decides whether a batch can be linked to an Event and what its production deadline is.</summary>
public static class BatchEventPolicy
{
    /// <summary>Checks a link between a batch and an Event.</summary>
    /// <param name="facts">The Event, or <see langword="null"/> when it does not exist.</param>
    /// <param name="hasSourceOrder">Whether the batch is made for a customer order.</param>
    /// <returns>Success, or the reason the link is refused.</returns>
    public static Result CanLink(BatchEventFacts? facts, bool hasSourceOrder)
    {
        if (hasSourceOrder)
        {
            return Result.Failure(ErrorCode.Validation, "A batch made for a customer order cannot also be linked to an event.");
        }

        if (facts is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The event does not exist.");
        }

        EventStatus status = EventStatusNames.FromStored(facts.Status);
        return status is EventStatus.Closed or EventStatus.Canceled
            ? Result.Failure(ErrorCode.Validation, "The event is closed or canceled, so a batch cannot be prepared for it.")
            : Result.Success();
    }

    /// <summary>
    /// Resolves the production deadline: an entered target date wins; without one, a linked Event's date is used and marked
    /// as coming from the Event.
    /// </summary>
    /// <param name="entered">The production deadline entered, or <see langword="null"/>.</param>
    /// <param name="facts">The linked Event, or <see langword="null"/>.</param>
    /// <returns>The target date and whether it is the Event date, or <see langword="null"/> when there is neither.</returns>
    public static (DateOnly Target, bool FromEvent)? ResolveTarget(DateOnly? entered, BatchEventFacts? facts)
    {
        if (entered is DateOnly date)
        {
            return (date, false);
        }

        return facts is null ? null : (facts.LocalDate, true);
    }
}
