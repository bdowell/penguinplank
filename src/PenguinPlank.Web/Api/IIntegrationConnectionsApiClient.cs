using PenguinPlank.Contracts.Integrations;

namespace PenguinPlank.Web.Api;

/// <summary>
/// Read-only typed client for the Owner-only <c>/api/v1/integrations/connections</c> endpoint.
/// </summary>
/// <remarks>
/// The response never carries a credential reference or secret. Registering, changing, or removing a
/// connection is out of scope for this client.
/// </remarks>
public interface IIntegrationConnectionsApiClient
{
    /// <summary>Lists every platform connection.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The connections, in server order.</returns>
    Task<ApiResult<IReadOnlyList<ConnectionResponse>>> ListConnectionsAsync(CancellationToken cancellationToken = default);
}
