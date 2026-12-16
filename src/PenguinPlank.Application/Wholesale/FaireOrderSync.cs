using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Wholesale;

/// <summary>The result of refreshing Faire orders from the API.</summary>
/// <param name="NewOrders">The count of new orders imported.</param>
/// <param name="UpdatedOrders">The count of existing orders updated.</param>
public sealed record FaireOrderRefreshResult(int NewOrders, int UpdatedOrders);

/// <summary>Synchronization status for Faire order sync.</summary>
/// <param name="LastSuccessfulSyncUtc">When the last successful sync completed.</param>
/// <param name="LastAttemptUtc">When a sync was last attempted.</param>
/// <param name="LastErrorMessage">The last error message, if any.</param>
public sealed record FaireOrderSyncStatus(
    DateTimeOffset? LastSuccessfulSyncUtc,
    DateTimeOffset? LastAttemptUtc,
    string? LastErrorMessage);

/// <summary>Boundary for synchronizing Faire orders from the Faire Brand API.</summary>
public interface IFaireOrderSync
{
    /// <summary>Refreshes Faire orders from the API, triggered manually by the owner.</summary>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The refresh result, or a failure.</returns>
    Task<Result<FaireOrderRefreshResult>> RefreshAsync(ActorContext actor, CancellationToken cancellationToken);

    /// <summary>Refreshes Faire orders from the API on a schedule.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The refresh result, or a failure.</returns>
    Task<Result<FaireOrderRefreshResult>> RefreshScheduledAsync(CancellationToken cancellationToken);

    /// <summary>Gets the current synchronization status.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The sync status.</returns>
    Task<FaireOrderSyncStatus> GetSyncStatusAsync(CancellationToken cancellationToken);
}
