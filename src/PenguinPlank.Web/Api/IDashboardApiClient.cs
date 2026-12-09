using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Dashboard;

namespace PenguinPlank.Web.Api;

/// <summary>Typed client for the Phase B dashboard and global search endpoints (both rate limited by the server).</summary>
public interface IDashboardApiClient
{
    /// <summary>Gets the dashboard panels.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The dashboard.</returns>
    Task<ApiResult<DashboardResponse>> GetDashboardAsync(CancellationToken cancellationToken = default);

    /// <summary>Lists the deadlines of every open customer order, for any signed-in role.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The deadlines.</returns>
    Task<ApiResult<IReadOnlyList<PenguinPlank.Contracts.Wholesale.OrderDeadlineResponse>>> ListOrderDeadlinesAsync(CancellationToken cancellationToken = default);

    /// <summary>Searches products, variants, pieces, and Events.</summary>
    /// <param name="text">The search text.</param>
    /// <param name="paging">The paging options; only page and page size apply.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page of results.</returns>
    Task<ApiResult<PagedResponse<SearchResultResponse>>> SearchAsync(string text, PagingOptions? paging = null, CancellationToken cancellationToken = default);
}
