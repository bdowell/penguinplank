using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The persistence boundary for inventory <b>queries</b>: balances, the movement ledger, and the
/// reconciliation replay (requirements 2.12, 1.9).
/// </summary>
/// <remarks>
/// Implemented in Infrastructure over parameterized queries; it never returns an <c>IQueryable</c>
/// or an EF entity. The actor is passed so the reader can withhold cost fields from Staff
/// (requirement 15.2). Expected failures are returned as a failed <see cref="Result{T}"/>.
/// </remarks>
public interface IInventoryReader
{
    /// <summary>Lists balances matching the query, as a page with a total count.</summary>
    /// <param name="query">The balance filter and paging intent.</param>
    /// <param name="actor">The authenticated actor, used to scope cost fields.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A page of <see cref="InventoryBalanceView"/> read models, or a failure.</returns>
    Task<Result<Page<InventoryBalanceView>>> ListBalancesAsync(InventoryBalanceQuery query, ActorContext actor, CancellationToken cancellationToken);

    /// <summary>Reads unreserved quantity at the Workshop, excluding quarantine and active allocations.</summary>
    /// <param name="variantId">The variant to check.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The quantity available to fulfill an unallocated order, or a failure.</returns>
    Task<Result<int>> GetAvailableQuantityAsync(Guid variantId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the Workshop Location. The business holds its stock in one place, so screens use it without asking.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The Workshop Location identifier, or <see langword="null"/> when no active Workshop Location exists.</returns>
    Task<Guid?> GetWorkshopLocationIdAsync(CancellationToken cancellationToken);

    /// <summary>Lists ledger movements matching the query, as a page with a total count.</summary>
    /// <param name="query">The movement filter and paging intent.</param>
    /// <param name="actor">The authenticated actor, used to scope cost fields.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A page of <see cref="InventoryMovementView"/> read models, or a failure.</returns>
    Task<Result<Page<InventoryMovementView>>> ListMovementsAsync(InventoryMovementQuery query, ActorContext actor, CancellationToken cancellationToken);

    /// <summary>
    /// Replays the signed sum of ledger lines for one variant and Location, for comparison with the
    /// stored balance quantity (the reconciliation check).
    /// </summary>
    /// <param name="variantId">The variant to replay.</param>
    /// <param name="locationId">The Location to replay.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The replayed quantity, or a failure.</returns>
    Task<Result<int>> ReplayBalanceAsync(Guid variantId, Guid locationId, ActorContext actor, CancellationToken cancellationToken);
}
