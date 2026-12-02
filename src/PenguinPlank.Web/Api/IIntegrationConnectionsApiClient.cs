using PenguinPlank.Contracts.Integrations;

namespace PenguinPlank.Web.Api;

/// <summary>
/// Typed client for the Owner-only <c>/api/v1/integrations/connections</c> endpoint.
/// </summary>
/// <remarks>
/// Responses never carry a credential reference or secret.
/// </remarks>
public interface IIntegrationConnectionsApiClient
{
    /// <summary>Lists every platform connection.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The connections, in server order.</returns>
    Task<ApiResult<IReadOnlyList<ConnectionResponse>>> ListConnectionsAsync(CancellationToken cancellationToken = default);

    /// <summary>Registers a new connection without a credential.</summary>
    /// <param name="connection">The connection details.</param>
    /// <param name="idempotencyKey">The key to reuse when retrying the same request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The created connection's identifier.</returns>
    Task<ApiResult<CreatedResource>> CreateConnectionAsync(
        RegisterConnectionContract connection,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);
}
