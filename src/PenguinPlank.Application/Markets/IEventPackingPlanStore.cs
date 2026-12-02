using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>
/// Persists the packing plan of an Event that a use case has already decided. The store makes no decision about what
/// the plan contains.
/// </summary>
public interface IEventPackingPlanStore
{
    /// <summary>
    /// Adds the lines of a new packing plan to an Event. It runs inside a transaction owned by the caller. It takes
    /// the Event row's update lock first, so two requests that race for the same Event queue here and the later one
    /// sees the committed plan.
    /// </summary>
    /// <param name="record">The decided plan lines.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// Success; <see cref="ErrorCode.NotFound"/> when the Event does not exist; <see cref="ErrorCode.EventClosed"/>
    /// when it is closed; <see cref="ErrorCode.IllegalStateTransition"/> when it is canceled or already has a packing
    /// plan.
    /// </returns>
    Task<Result> CreatePlanAsync(NewPackingPlanRecord record, CancellationToken cancellationToken);
}

/// <summary>A decided packing plan for one Event.</summary>
public sealed record NewPackingPlanRecord
{
    /// <summary>The Event the plan belongs to.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The plan lines.</summary>
    public required IReadOnlyList<NewPackingPlanLineRecord> Lines { get; init; }

    /// <summary>The creation instant.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>A decided packing plan line with its new identifier.</summary>
/// <param name="LineId">The new line identifier.</param>
/// <param name="Line">The copied line values.</param>
public sealed record NewPackingPlanLineRecord(Guid LineId, PackingPlanLine Line);
