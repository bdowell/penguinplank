using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>
/// Persists Event changes that a use case has already decided. The store makes no business decision.
/// </summary>
public interface IEventStore
{
    /// <summary>
    /// Inserts a new Event and its one Event Location in a single write, so both exist or neither does
    /// (requirement 6.4).
    /// </summary>
    /// <param name="record">The decided Event and Location.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when both rows are saved.</returns>
    Task CreateEventAsync(NewEventRecord record, CancellationToken cancellationToken);

    /// <summary>Gets the stored status and row version of an Event.</summary>
    /// <param name="eventId">The Event identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The snapshot, or <see langword="null"/> when the Event does not exist.</returns>
    Task<EventStatusSnapshot?> GetStatusSnapshotAsync(Guid eventId, CancellationToken cancellationToken);

    /// <summary>
    /// Applies a decided edit, requiring the stored row version to equal <paramref name="expectedRowVersion"/>.
    /// </summary>
    /// <param name="record">The decided edit.</param>
    /// <param name="expectedRowVersion">The decoded <c>If-Match</c> token.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new row version; <see cref="ErrorCode.StaleVersion"/> when the Event changed since it was read; or
    /// <see cref="ErrorCode.NotFound"/> when it does not exist.
    /// </returns>
    Task<Result<byte[]>> SaveEditAsync(
        EventEditRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    /// <summary>
    /// Applies a decided status change, requiring the stored row version to equal
    /// <paramref name="expectedRowVersion"/>.
    /// </summary>
    /// <param name="record">The decided change.</param>
    /// <param name="expectedRowVersion">The decoded <c>If-Match</c> token.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new row version; <see cref="ErrorCode.StaleVersion"/> when the Event changed since it was read; or
    /// <see cref="ErrorCode.NotFound"/> when it does not exist.
    /// </returns>
    Task<Result<byte[]>> SaveStatusAsync(
        EventStatusChangeRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

/// <summary>A decided new Event together with its Event Location.</summary>
public sealed record NewEventRecord
{
    /// <summary>The new Event identifier.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The new Event Location identifier.</summary>
    public required Guid LocationId { get; init; }

    /// <summary>The unique business code of the Event Location.</summary>
    public required string LocationCode { get; init; }

    /// <summary>The validated details.</summary>
    public required EventDetails Details { get; init; }

    /// <summary>The initial status.</summary>
    public required EventStatus Status { get; init; }

    /// <summary>The creation instant.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>A decided edit of an existing Event.</summary>
public sealed record EventEditRecord
{
    /// <summary>The Event being edited.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The validated replacement details.</summary>
    public required EventDetails Details { get; init; }

    /// <summary>The edit instant.</summary>
    public required DateTimeOffset UpdatedAtUtc { get; init; }
}

/// <summary>A decided status change of an existing Event.</summary>
public sealed record EventStatusChangeRecord
{
    /// <summary>The Event whose status changes.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The new status.</summary>
    public required EventStatus Status { get; init; }

    /// <summary>The change instant.</summary>
    public required DateTimeOffset UpdatedAtUtc { get; init; }
}

/// <summary>The stored status and version of an Event.</summary>
/// <param name="Status">The stored status.</param>
/// <param name="RowVersion">The stored row version.</param>
public sealed record EventStatusSnapshot(EventStatus Status, byte[] RowVersion);
