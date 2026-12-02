using PenguinPlank.Contracts.Integrations;

namespace PenguinPlank.Web.Api;

/// <summary>Default <see cref="IIntegrationConnectionsApiClient"/> over <see cref="ApiRequestSender"/>.</summary>
public sealed class IntegrationConnectionsApiClient : IIntegrationConnectionsApiClient
{
    private const string Connections = "api/v1/integrations/connections";

    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    /// <param name="sender">The request sender.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sender"/> is <see langword="null"/>.</exception>
    public IntegrationConnectionsApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<IReadOnlyList<ConnectionResponse>>> ListConnectionsAsync(CancellationToken cancellationToken = default) =>
        _sender.GetAsync<IReadOnlyList<ConnectionResponse>>(Connections, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<CreatedResource>> CreateConnectionAsync(
        RegisterConnectionContract connection,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default) =>
        _sender.SendAsync<RegisterConnectionContract, CreatedResource>(
            HttpMethod.Post, Connections, connection, ifMatch: null, idempotencyKey, cancellationToken);
}
