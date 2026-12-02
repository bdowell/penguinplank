using PenguinPlank.Contracts.Sales;

namespace PenguinPlank.Web.Api;

/// <summary>Typed client for Event reconciliation: ending counts, variance resolution, and close.</summary>
/// <remarks>
/// These endpoints are rate limited by the server. Each command returns the refreshed reconciliation.
/// Variance resolution is Owner only on the server.
/// </remarks>
public interface IReconciliationApiClient
{
    /// <summary>Gets the reconciliation of an Event.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The reconciliation, including variances and remaining Event Location stock.</returns>
    Task<ApiResult<EventReconciliationResponse>> GetReconciliationAsync(Guid eventId, CancellationToken cancellationToken = default);

    /// <summary>Records an ending count for a variant.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="request">The counted quantity.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The refreshed reconciliation.</returns>
    Task<ApiResult<EventReconciliationResponse>> RecordCountAsync(Guid eventId, EventCountContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Resolves a variance with a reason (Owner only on the server).</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="request">The variant, optional piece, and reason.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The refreshed reconciliation.</returns>
    Task<ApiResult<EventReconciliationResponse>> ResolveVarianceAsync(Guid eventId, ResolveVarianceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Closes an Event.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The refreshed reconciliation.</returns>
    Task<ApiResult<EventReconciliationResponse>> CloseEventAsync(Guid eventId, string? idempotencyKey = null, CancellationToken cancellationToken = default);
}
