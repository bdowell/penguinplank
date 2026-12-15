using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The persistence boundary for public delivery links. The store keeps only the token hash, an expiry and a revoked
/// time; it never sees the token.
/// </summary>
public interface IDeliveryLinkStore
{
    /// <summary>
    /// Creates a link. Refused with <see cref="ErrorCode.Validation"/> when the expiry is not after the issue time, the
    /// image is purged, or the hash is already in use, and with <see cref="ErrorCode.NotFound"/> for an unknown image or approval.
    /// </summary>
    /// <param name="link">The new link.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The created link, or a failure.</returns>
    Task<Result<DeliveryLinkRecord>> CreateAsync(NewDeliveryLink link, CancellationToken cancellationToken);

    /// <summary>Finds a link by token hash.</summary>
    /// <param name="tokenHash">The token hash.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The link, or <see langword="null"/>.</returns>
    Task<DeliveryLinkRecord?> FindByTokenHashAsync(DeliveryTokenHash tokenHash, CancellationToken cancellationToken);

    /// <summary>
    /// Counts one serve, atomically, only when the link is still servable (not revoked, not expired, image not purged).
    /// </summary>
    /// <param name="linkId">The link id.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true"/> when the serve was counted; <see langword="false"/> when the link is not servable.</returns>
    Task<bool> TryRecordServeAsync(Guid linkId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Revokes a link. The revoked time is set once; revoking again changes nothing.</summary>
    /// <param name="linkId">The link id.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true"/> when the link exists.</returns>
    Task<bool> RevokeAsync(Guid linkId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Revokes every unrevoked link of an approval.</summary>
    /// <param name="approvalId">The approval id.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of links that were revoked by this call.</returns>
    Task<int> RevokeForApprovalAsync(Guid approvalId, DateTimeOffset nowUtc, CancellationToken cancellationToken);
}
