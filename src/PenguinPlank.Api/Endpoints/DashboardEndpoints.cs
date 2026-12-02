using PenguinPlank.Api.Composition;
using PenguinPlank.Application.Dashboard;
using PenguinPlank.Application.IdentityAdministration.Authorization;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin <c>GET /api/v1/dashboard</c> endpoint onto <see cref="BuildDashboardUseCase"/>
/// (requirements 13.1 to 13.5, 13.9, 13.10, 15.10).
/// </summary>
/// <remarks>
/// The route is open to Staff and Owner and uses the costly rate-limit policy, because every request aggregates
/// current data on demand. The response carries no fee, cost, margin, or profit field for either role.
/// </remarks>
public static class DashboardEndpoints
{
    /// <summary>The route of the dashboard.</summary>
    public const string Route = CatalogEndpoints.RoutePrefix + "/dashboard";

    /// <summary>Maps the endpoint onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapDashboardEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        routes
            .MapGet(Route, async (HttpContext httpContext, BuildDashboardUseCase useCase) =>
            {
                DashboardView view = await useCase.BuildAsync(httpContext.RequestAborted).ConfigureAwait(false);
                return Microsoft.AspNetCore.Http.Results.Ok(DashboardContractMapper.ToResponse(view));
            })
            .RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner)
            .RequireRateLimiting(RateLimitingOptions.CostlyPolicyName);

        // The search endpoint (task 12.3) is part of the same dashboard-and-search surface.
        routes.MapSearchEndpoints();

        return routes;
    }
}
