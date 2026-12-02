using PenguinPlank.Api.Composition;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Dashboard;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin <c>GET /api/v1/search?q=</c> endpoint onto <see cref="SearchUseCase"/> (requirements 13.6 to 13.8).
/// </summary>
/// <remarks>
/// The route is open to Staff and Owner and uses the costly rate-limit policy. Paging uses the shared
/// <c>page</c> and <c>pageSize</c> parameters (default 50, maximum 200). Results contain no Owner-only field.
/// </remarks>
public static class SearchEndpoints
{
    /// <summary>The route of the search.</summary>
    public const string Route = CatalogEndpoints.RoutePrefix + "/search";

    /// <summary>Maps the endpoint onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapSearchEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        routes
            .MapGet(Route, async (HttpContext httpContext, SearchUseCase useCase, string? q, int? page, int? pageSize) =>
            {
                var request = new PageRequest(page ?? PageRequest.MinimumPageNumber, pageSize);
                Result<Page<SearchResultView>> result = await useCase
                    .SearchAsync(q, request, httpContext.RequestAborted)
                    .ConfigureAwait(false);

                return result.IsFailure
                    ? CatalogResults.Problem(result.Error, httpContext)
                    : Microsoft.AspNetCore.Http.Results.Ok(ToResponse(result.Value));
            })
            .RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner)
            .RequireRateLimiting(RateLimitingOptions.CostlyPolicyName);

        return routes;
    }

    /// <summary>Maps a page of hits to the paged response and attaches each record's API path.</summary>
    /// <param name="page">The page of hits.</param>
    /// <returns>The paged response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="page"/> is <see langword="null"/>.</exception>
    public static PagedResponse<SearchResultResponse> ToResponse(Page<SearchResultView> page)
    {
        System.ArgumentNullException.ThrowIfNull(page);

        return new PagedResponse<SearchResultResponse>
        {
            Items =
            [
                .. page.Items.Select(item => new SearchResultResponse
                {
                    Kind = item.Kind.ToString(),
                    Id = item.Id,
                    Title = item.Title,
                    Subtitle = item.Subtitle,
                    Link = LinkFor(item),
                }),
            ],
            TotalCount = page.TotalCount,
            PageNumber = page.PageNumber,
            PageSize = page.PageSize,
        };
    }

    private static string LinkFor(SearchResultView item) => item.Kind switch
    {
        SearchResultKind.Product => $"{CatalogEndpoints.RoutePrefix}/products/{item.Id}",
        SearchResultKind.Variant => $"{CatalogEndpoints.RoutePrefix}/variants/{item.Id}",
        SearchResultKind.Piece => $"{CatalogEndpoints.RoutePrefix}/pieces/{item.Id}",
        SearchResultKind.Event => $"{CatalogEndpoints.RoutePrefix}/events/{item.Id}",
        _ => throw new System.ArgumentOutOfRangeException(nameof(item), item.Kind, "Unknown search result kind."),
    };
}
