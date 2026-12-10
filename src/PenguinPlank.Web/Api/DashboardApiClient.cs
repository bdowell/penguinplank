using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Dashboard;

namespace PenguinPlank.Web.Api;

/// <summary>Default <see cref="IDashboardApiClient"/> over <see cref="ApiRequestSender"/>.</summary>
public sealed class DashboardApiClient : IDashboardApiClient
{
    private const string Dashboard = "api/v1/dashboard";
    private const string Search = "api/v1/search";

    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    /// <param name="sender">The request sender.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sender"/> is <see langword="null"/>.</exception>
    public DashboardApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<DashboardResponse>> GetDashboardAsync(CancellationToken cancellationToken = default) =>
        _sender.GetAsync<DashboardResponse>(Dashboard, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<IReadOnlyList<PenguinPlank.Contracts.Wholesale.OrderDeadlineResponse>>> ListOrderDeadlinesAsync(CancellationToken cancellationToken = default) =>
        _sender.GetAsync<IReadOnlyList<PenguinPlank.Contracts.Wholesale.OrderDeadlineResponse>>("api/v1/order-deadlines", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<PagedResponse<SearchResultResponse>>> SearchAsync(string text, PagingOptions? paging = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        PagingOptions options = paging ?? new PagingOptions();
        string query = QueryStringBuilder.Build(
        [
            new("q", text),
            new("page", QueryStringBuilder.Number(options.Page)),
            new("pageSize", QueryStringBuilder.Number(options.PageSize)),
        ]);
        return _sender.GetAsync<PagedResponse<SearchResultResponse>>($"{Search}{query}", cancellationToken);
    }
}
