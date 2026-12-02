using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Markets;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin <c>GET /api/v1/events/{id}/packing-list</c> endpoint onto <see cref="GetPackingListUseCase"/>
/// (requirements 14.1, 14.2 and 14.7).
/// </summary>
/// <remarks>Open to Staff and Owner. The response has no fee or cost field for either role. An unknown Event is a 404.</remarks>
public static class PackingListEndpoints
{
    /// <summary>Maps the endpoint onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapPackingListEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        routes
            .MapGet(EventEndpoints.RoutePrefix + "/{id:guid}/packing-list", async (
                HttpContext httpContext,
                GetPackingListUseCase useCase,
                Guid id) =>
            {
                PackingListView? view = await useCase.GetAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
                return view is null
                    ? CatalogResults.NotFound(httpContext, "No event matches the supplied id.")
                    : Microsoft.AspNetCore.Http.Results.Ok(PackingListContractMapper.ToResponse(view));
            })
            .RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner);

        return routes;
    }
}
