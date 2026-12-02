using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>
/// Reads and writes the Event-level facts that returning stock and canceling an Event rest on. The store makes no
/// business decision. It never writes a ledger entry or changes an inventory balance.
/// </summary>
public interface IEventStockStore
{
    /// <summary>Gets an Event's status, version and the Locations a stock return moves between.</summary>
    /// <param name="eventId">The Event identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The context, or <see langword="null"/> when the Event does not exist.</returns>
    Task<EventStockContext?> GetContextAsync(Guid eventId, CancellationToken cancellationToken);

    /// <summary>Lists the stock currently held at an Event Location, one line per variant with a positive quantity.</summary>
    /// <param name="eventLocationId">The Event Location.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The lines ordered by label, then variant. Empty when nothing is held.</returns>
    Task<IReadOnlyList<EventStockLine>> ListStockAsync(Guid eventLocationId, CancellationToken cancellationToken);

    /// <summary>
    /// Sets every Reserved allocation of an Event to Released. Fulfilled allocations are left as they are, and no
    /// balance changes. It runs inside a transaction owned by the caller.
    /// </summary>
    /// <param name="eventId">The Event whose allocations are released.</param>
    /// <param name="releasedAtUtc">The release instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The number of allocations released, or <see cref="ErrorCode.StaleVersion"/> when an allocation changed (for
    /// example by a concurrent pack) while it was being released.
    /// </returns>
    Task<Result<int>> ReleaseUnfulfilledAllocationsAsync(
        Guid eventId,
        DateTimeOffset releasedAtUtc,
        CancellationToken cancellationToken);
}

/// <summary>An Event's status, version and the Locations a stock return moves between.</summary>
/// <param name="Status">The stored status.</param>
/// <param name="RowVersion">The stored row version.</param>
/// <param name="EventLocationId">The Event's Location, or <see langword="null"/> when none exists.</param>
/// <param name="WorkshopLocationId">The active Workshop Location, or <see langword="null"/> when none exists.</param>
public sealed record EventStockContext(
    EventStatus Status,
    byte[] RowVersion,
    Guid? EventLocationId,
    Guid? WorkshopLocationId);

/// <summary>The stock of one variant held at an Event Location.</summary>
public sealed record EventStockLine
{
    /// <summary>The variant held.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The variant's name or SKU, or <see langword="null"/> when it no longer exists.</summary>
    public string? Label { get; init; }

    /// <summary>How the variant's stock is tracked.</summary>
    public required TrackingMode TrackingMode { get; init; }

    /// <summary>The whole-unit quantity held.</summary>
    public required int Quantity { get; init; }

    /// <summary>The pieces held, for a serialized variant. Empty otherwise.</summary>
    public required IReadOnlyList<Guid> PieceIds { get; init; }
}
