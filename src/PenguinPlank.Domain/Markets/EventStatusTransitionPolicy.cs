using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>
/// Decides which <see cref="EventStatus"/> transitions are legal (requirement 6.6).
/// </summary>
/// <remarks>
/// Legal transitions: Planned to Applied, Accepted or Canceled; Applied to Planned (application withdrawn),
/// Accepted or Canceled; Accepted to InProgress or Canceled; InProgress to Closed or Canceled.
/// Closed and Canceled are final. A transition to the current status is not legal.
/// </remarks>
public static class EventStatusTransitionPolicy
{
    private static readonly Dictionary<EventStatus, EventStatus[]> s_legalTransitions = new()
    {
        [EventStatus.Planned] = [EventStatus.Applied, EventStatus.Accepted, EventStatus.Canceled],
        [EventStatus.Applied] = [EventStatus.Planned, EventStatus.Accepted, EventStatus.Canceled],
        [EventStatus.Accepted] = [EventStatus.InProgress, EventStatus.Canceled],
        [EventStatus.InProgress] = [EventStatus.Closed, EventStatus.Canceled],
        [EventStatus.Closed] = [],
        [EventStatus.Canceled] = [],
    };

    /// <summary>Validates a requested status change.</summary>
    /// <param name="current">The stored status.</param>
    /// <param name="requested">The requested status.</param>
    /// <returns>Success, or an <see cref="ErrorCode.IllegalStateTransition"/> failure.</returns>
    public static Result ValidateTransition(EventStatus current, EventStatus requested)
    {
        return s_legalTransitions.TryGetValue(current, out EventStatus[]? allowed) && allowed.Contains(requested)
            ? Result.Success()
            : Result.Failure(
                ErrorCode.IllegalStateTransition,
                $"An event cannot change from {current} to {requested}.");
    }
}
