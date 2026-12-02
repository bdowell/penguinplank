using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>Decides drying/curing wait times and whether a transition may proceed (requirements 4.7, 4.8, 4.9).</summary>
public static class WaitUntilPolicy
{
    /// <summary>Calculates the earliest instant the next stage may be entered.</summary>
    /// <param name="stageEnteredAtUtc">When the current stage was entered.</param>
    /// <param name="expectedWaitHours">The stage's expected wait in whole hours; must not be negative.</param>
    /// <returns>The entry instant plus the wait.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="expectedWaitHours"/> is negative.</exception>
    public static DateTimeOffset Calculate(DateTimeOffset stageEnteredAtUtc, int expectedWaitHours)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedWaitHours);
        return stageEnteredAtUtc.AddHours(expectedWaitHours);
    }

    /// <summary>
    /// Allows a transition once the wait has elapsed. Before then it is rejected, unless an Owner override
    /// with a non-empty reason is supplied.
    /// </summary>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="waitUntilUtc">The recorded wait-until instant, if any.</param>
    /// <param name="ownerOverride">Whether an Owner is overriding the wait.</param>
    /// <param name="overrideReason">The override reason; required when overriding an active wait.</param>
    /// <returns>
    /// Success; <see cref="ErrorCode.WaitPeriodActive"/> naming the remaining wait; or
    /// <see cref="ErrorCode.Validation"/> when an override lacks a reason.
    /// </returns>
    public static Result ValidateTransitionAllowed(
        DateTimeOffset nowUtc,
        DateTimeOffset? waitUntilUtc,
        bool ownerOverride,
        string? overrideReason)
    {
        if (waitUntilUtc is null || nowUtc >= waitUntilUtc.Value)
        {
            return Result.Success();
        }

        if (!ownerOverride)
        {
            TimeSpan remaining = waitUntilUtc.Value - nowUtc;
            return Result.Failure(
                ErrorCode.WaitPeriodActive,
                $"The wait period has {Math.Ceiling(remaining.TotalMinutes)} minute(s) remaining.");
        }

        return string.IsNullOrWhiteSpace(overrideReason)
            ? Result.Failure(ErrorCode.Validation, "A reason is required to override a wait period.")
            : Result.Success();
    }
}
