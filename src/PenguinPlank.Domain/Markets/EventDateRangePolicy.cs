using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>Validates the ordering of an Event's start, end, setup and load-out instants (requirement 6.2).</summary>
public static class EventDateRangePolicy
{
    /// <summary>
    /// Requires the end not to precede the start, the setup time not to follow the start, and the load-out time
    /// not to precede the end. Equal instants are allowed.
    /// </summary>
    /// <param name="start">The Event start.</param>
    /// <param name="end">The Event end.</param>
    /// <param name="setup">The optional setup time.</param>
    /// <param name="loadOut">The optional load-out time.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result Validate(DateTimeOffset start, DateTimeOffset end, DateTimeOffset? setup, DateTimeOffset? loadOut)
    {
        if (end < start)
        {
            return Result.Failure(ErrorCode.Validation, "The event end must not be earlier than its start.");
        }

        if (setup is { } setupTime && setupTime > start)
        {
            return Result.Failure(ErrorCode.Validation, "The setup time must not be later than the event start.");
        }

        if (loadOut is { } loadOutTime && loadOutTime < end)
        {
            return Result.Failure(ErrorCode.Validation, "The load-out time must not be earlier than the event end.");
        }

        return Result.Success();
    }
}
