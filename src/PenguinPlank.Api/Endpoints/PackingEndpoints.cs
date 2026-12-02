using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Markets;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin packing endpoints onto <see cref="IPackingTemplateReader"/>, <see cref="CreatePackingTemplateUseCase"/>,
/// <see cref="CreatePackingPlanUseCase"/> and <see cref="IEventPackingReader"/> (requirements 6.8 to 6.10).
/// </summary>
/// <remarks>
/// <para>
/// <b>Templates.</b> <c>GET /packing-templates</c> lists with paging, <c>GET /packing-templates/{id}</c> returns one
/// template with its items and sends its <c>ETag</c>, and <c>POST /packing-templates</c> creates one under an
/// <c>Idempotency-Key</c>. All are open to Staff and Owner.
/// </para>
/// <para>
/// <b>Event plans.</b> <c>POST /events/{id}/packing-plan</c> copies a template into the Event's packing lines under an
/// <c>Idempotency-Key</c>. <c>GET /events/{id}/packing-items</c> lists the lines with products, consumables and
/// equipment as separate lists. Both are open to Staff and Owner. Every command validates the CSRF token and sets the
/// authenticated actor on the scoped <see cref="IActorContextAccessor"/> so the audit interceptor attributes the write.
/// </para>
/// </remarks>
public static class PackingEndpoints
{
    /// <summary>The route prefix of the packing template endpoints.</summary>
    public const string TemplateRoutePrefix = CatalogEndpoints.RoutePrefix + "/packing-templates";

    /// <summary>Maps the packing endpoints onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapPackingEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        MapTemplateEndpoints(routes.MapGroup(TemplateRoutePrefix).RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner));
        MapEventPlanEndpoints(routes.MapGroup(EventEndpoints.RoutePrefix).RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner));

        return routes;
    }

    private static void MapTemplateEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/", async (
            HttpContext httpContext,
            IPackingTemplateReader reader,
            int? page = null,
            int? pageSize = null) =>
        {
            Page<PackingTemplateView> result = await reader
                .ListAsync(CatalogQueryBinder.BuildPageRequest(page, pageSize, sort: null, desc: false), httpContext.RequestAborted)
                .ConfigureAwait(false);
            return Microsoft.AspNetCore.Http.Results.Ok(
                CatalogContractMapper.ToPagedResponse(result, PackingContractMapper.ToResponse));
        });

        group.MapGet("/{id:guid}", async (HttpContext httpContext, IPackingTemplateReader reader, Guid id) =>
        {
            PackingTemplateView? view = await reader.GetAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
            if (view is null)
            {
                return CatalogResults.NotFound(httpContext, "No packing template matches the supplied id.");
            }

            // The read model's token is already a quoted strong ETag, so it is the header value as is.
            httpContext.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.ETag] = view.ETagToken;
            return Microsoft.AspNetCore.Http.Results.Ok(PackingContractMapper.ToResponse(view));
        });

        group.MapPost("/", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            CreatePackingTemplateUseCase useCase,
            PackingTemplateContract body) =>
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
                return MissingIdempotencyKey(httpContext);
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);

            Result<Guid> result = await useCase
                .CreateAsync(PackingContractMapper.ToDraft(body), key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            return Microsoft.AspNetCore.Http.Results.Created(
                $"{TemplateRoutePrefix}/{result.Value}",
                new { id = result.Value });
        });
    }

    private static void MapEventPlanEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/{id:guid}/packing-items", async (HttpContext httpContext, IEventPackingReader reader, Guid id) =>
        {
            IReadOnlyList<EventPackingItemView>? items = await reader.ListAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
            return items is null
                ? CatalogResults.NotFound(httpContext, "No event matches the supplied id.")
                : Microsoft.AspNetCore.Http.Results.Ok(PackingContractMapper.ToResponse(id, items));
        });

        group.MapPost("/{id:guid}/packing-plan", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            CreatePackingPlanUseCase useCase,
            Guid id,
            CreatePackingPlanContract body) =>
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
                return MissingIdempotencyKey(httpContext);
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);

            Result<int> result = await useCase
                .CreateAsync(
                    new CreatePackingPlanRequest(id, body.TemplateId ?? Guid.Empty),
                    key,
                    actor,
                    httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            return Microsoft.AspNetCore.Http.Results.Created(
                $"{EventEndpoints.RoutePrefix}/{id}/packing-items",
                new PackingPlanCreatedResponse { EventId = id, ItemCount = result.Value });
        });
    }

    private static IResult MissingIdempotencyKey(HttpContext httpContext) =>
        MalformedRequest(
            httpContext,
            $"The '{MutationHeaders.IdempotencyKeyHeader}' header is required on a mutating request.");

    private static IResult MalformedRequest(HttpContext httpContext, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), httpContext);
}
