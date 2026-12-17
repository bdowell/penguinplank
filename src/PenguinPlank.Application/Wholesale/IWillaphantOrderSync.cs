using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Wholesale;

/// <summary>Boundary for synchronizing Willaphant order emails from IMAP mailbox.</summary>
public interface IWillaphantOrderSync
{
    /// <summary>
    /// Manually refreshes Willaphant orders from the mailbox (Owner-only action).
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The sync result with counts, or failure if sync is already running or not configured.</returns>
    Task<Result<WillaphantOrderRefreshResult>> RefreshAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Scheduled automatic refresh called by the hosted service (no authorization check).
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The sync result with counts, or failure if sync is already running or not configured.</returns>
    Task<Result<WillaphantOrderRefreshResult>> RefreshScheduledAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gets the current sync status and review queue counts.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The sync status.</returns>
    Task<WillaphantOrderSyncStatus> GetSyncStatusAsync(CancellationToken cancellationToken);
}
