using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Markets;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin allocation endpoints onto <see cref="IEventAllocationReader"/>, <see cref="CreateAllocationUseCase"/>
/// and <see cref="ReleaseAllocationUseCase"/> (requirements 7.1 to 7.10).
/// </summary>
/// <remarks>
/// <para>
/// <b>Reads.</b> <c>GET /events/{id}/allocations</c> lists an Event's allocations, each with its <c>ETag</c>, and the
/// planned, allocated, packed and shortage quantities of each variant. It is open to Staff and Owner.
/// </para>
/// <para>
/// <b>Commands.</b> <c>POST /events/{id}/allocations</c> (create, <c>Idempotency-Key</c> required) and
/// <c>POST /allocations/{id}/release</c> (<c>If-Match</c> required) are Owner only, matching the Owner's role as the
/// planner of Event stock. Every command validates the CSRF token and sets the authenticated actor on the scoped
/// <see cref="IActorContextAccessor"/> so the audit interceptor attributes the write. A successful release returns
/// <c>204</c> with the new <c>ETag</c> header.
/// </para>
/// </remarks>
public static class AllocationEndpoints
{
    /// <summary>The route prefix of the allocation release endpoint.</summary>
    public const string RoutePrefix = CatalogEndpoints.RoutePrefix + "/allocations";

    /// <summary>Maps the allocation endpoints onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapAllocationEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        MapEventAllocationEndpoints(routes.MapGroup(EventEndpoints.RoutePrefix).RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner));
        MapReleaseEndpoint(routes.MapGroup(RoutePrefix).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly));

        return routes;
    }

    private static void MapEventAllocationEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/{id:guid}/allocations", async (HttpContext httpContext, IEventAllocationReader reader, Guid id) =>
        {
            EventAllocationsView? view = await reader.ListAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
            return view is null
                ? CatalogResults.NotFound(httpContext, "No event matches the supplied id.")
                : Microsoft.AspNetCore.Http.Results.Ok(AllocationContractMapper.ToResponse(view));
        });

        group.MapPost("/{id:guid}/allocations", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            CreateAllocationUseCase useCase,
            Guid id,
            CreateAllocationContract body) =>
        {
            IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
            if (csrfFailure is not null)
            {
                return csrfFailure;
            }

            if (body is null)
            {
                return MalformedRequest(httpContext, "A request body is required.");
            }

            if (!MutationHeaders.TryGetIdempotencyKey(httpContext, out string? key))
            {
                return MalformedRequest(
                    httpContext,
                    $"The '{MutationHeaders.IdempotencyKeyHeader}' header is required on a mutating request.");
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);

            Result<Guid> result = await useCase
                .CreateAsync(AllocationContractMapper.ToRequest(id, body), key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            return Microsoft.AspNetCore.Http.Results.Created(
                $"{EventEndpoints.RoutePrefix}/{id}/allocations",
                new AllocationCreatedResponse { Id = result.Value });
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);
    }

    private static void MapReleaseEndpoint(RouteGroupBuilder group)
    {
        group.MapPost("/{id:guid}/release", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            ReleaseAllocationUseCase useCase,
            Guid id) =>
        {
            IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
            if (csrfFailure is not null)
            {
                return csrfFailure;
            }

            if (!MutationHeaders.TryGetIfMatch(httpContext, out string? expectedVersion))
            {
                return MalformedRequest(
                    httpContext,
                    "The 'If-Match' header is required to change a mutable record (optimistic concurrency).");
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);

            Result<byte[]> result = await useCase
                .ReleaseAsync(new ReleaseAllocationRequest(id, expectedVersion), actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            httpContext.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.ETag] = ETag.Encode(result.Value);
            return Microsoft.AspNetCore.Http.Results.NoContent();
        });
    }

    private static IResult MalformedRequest(HttpContext httpContext, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), httpContext);
}
