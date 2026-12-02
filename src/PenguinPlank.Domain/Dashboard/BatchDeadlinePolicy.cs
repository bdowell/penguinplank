using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Dashboard;

/// <summary>A production batch considered for the dashboard's deadline panel.</summary>
/// <param name="BatchId">The batch id.</param>
/// <param name="TargetDate">The stored target date (anchored at the start of its local day), or null when unset.</param>
public sealed record BatchDeadlineInput(Guid BatchId, DateTimeOffset? TargetDate);

/// <summary>A batch with its dashboard deadline marks.</summary>
/// <param name="BatchId">The batch id.</param>
/// <param name="TargetDate">The stored target date, or null when unset.</param>
/// <param name="IsOverdue">Whether the target date's local day has ended.</param>
/// <param name="IsDueBeforeNextEvent">Whether the target date is earlier than the next upcoming Event's start.</param>
public sealed record BatchDeadlineFlag(Guid BatchId, DateTimeOffset? TargetDate, bool IsOverdue, bool IsDueBeforeNextEvent);

/// <summary>Orders production batches by target date and marks overdue and due-before-next-event batches (requirements 13.2, 13.11).</summary>
public static class BatchDeadlinePolicy
{
    /// <summary>
    /// Orders batches by target date (undated last, then by id) and flags each one.
    /// </summary>
    /// <remarks>
    /// A target date is a local calendar date, so a batch is overdue only once its local day in
    /// <paramref name="targetDateZone"/> is before the current local day: a batch due today is not yet overdue.
    /// A batch is due before the next Event when its target instant is earlier than the Event start instant.
    /// A batch without a target date is never flagged.
    /// </remarks>
    /// <param name="batches">The batches to flag.</param>
    /// <param name="nowUtc">The current instant, from an injected <see cref="TimeProvider"/>.</param>
    /// <param name="targetDateZone">The timezone in which target dates are local calendar dates.</param>
    /// <param name="nextEventStart">The start of the next upcoming Event, or null when there is none.</param>
    /// <returns>The flagged batches in target-date order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="batches"/> or <paramref name="targetDateZone"/> is null.</exception>
    public static IReadOnlyList<BatchDeadlineFlag> Flag(
        IEnumerable<BatchDeadlineInput> batches,
        DateTimeOffset nowUtc,
        TimeZoneInfo targetDateZone,
        DateTimeOffset? nextEventStart)
    {
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(targetDateZone);

        DateOnly today = LocalDateConverter.ToLocalDate(nowUtc, targetDateZone);

        return batches
            .OrderBy(batch => batch.TargetDate is null)
            .ThenBy(batch => batch.TargetDate)
            .ThenBy(batch => batch.BatchId)
            .Select(batch => ToFlag(batch, today, targetDateZone, nextEventStart))
            .ToList();
    }

    private static BatchDeadlineFlag ToFlag(
        BatchDeadlineInput batch,
        DateOnly today,
        TimeZoneInfo zone,
        DateTimeOffset? nextEventStart)
    {
        if (batch.TargetDate is not { } target)
        {
            return new BatchDeadlineFlag(batch.BatchId, null, IsOverdue: false, IsDueBeforeNextEvent: false);
        }

        bool isOverdue = LocalDateConverter.ToLocalDate(target, zone) < today;
        bool isDueBeforeNextEvent = nextEventStart is { } eventStart && target < eventStart;
        return new BatchDeadlineFlag(batch.BatchId, target, isOverdue, isDueBeforeNextEvent);
    }
}
