using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// Scheduling facts stored with an approval for display. They are immutable and are not part of the approval content
/// hash (<see cref="ApprovalContentHasher"/> covers only <see cref="ApprovalContent"/>).
/// </summary>
/// <param name="PlannedLocalDateTime">The wall-clock time the Owner chose, in <paramref name="SchedulingZoneId"/>.</param>
/// <param name="SchedulingZoneId">The IANA scheduling zone id.</param>
/// <param name="FallbackOccurrence">Which occurrence of a repeated local time the Owner chose, or <see langword="null"/> when the time is not ambiguous.</param>
public sealed record ApprovalScheduleMetadata(
    DateTime PlannedLocalDateTime,
    string SchedulingZoneId,
    AmbiguousOccurrence? FallbackOccurrence);
