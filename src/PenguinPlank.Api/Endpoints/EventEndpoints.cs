using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Markets;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin <c>/api/v1/events</c> endpoints onto <see cref="IEventReader"/>, <see cref="CreateEventUseCase"/>,
/// <see cref="EditEventUseCase"/> and <see cref="ChangeEventStatusUseCase"/> (requirements 6.1 to 6.7, 6.11, 6.12,
/// 15.4).
/// </summary>
/// <remarks>
/// <para>
/// <b>Reads.</b> <c>GET /events</c> lists with status and start-date filters, a stable sort and paging;
/// <c>GET /events/{id}</c> returns one Event and sends its <c>ETag</c>. Both are open to Staff and Owner. The
/// fee fields are returned only to an Owner.
/// </para>
/// <para>
/// <b>Commands.</b> <c>POST /events</c> (create) and <c>PATCH /events/{id}</c> (edit) are Owner only, so Staff is
/// refused before a handler runs. Create requires an <c>Idempotency-Key</c>; edit requires <c>If-Match</c> and
/// replaces every editable field. <c>POST /events/{id}/status</c> is open to Staff and Owner and requires
/// <c>If-Match</c>. Every command validates the CSRF token and sets the authenticated actor on the scoped
/// <see cref="IActorContextAccessor"/> so the audit interceptor attributes the write. A successful edit or status
/// change returns <c>204</c> with the new <c>ETag</c> header.
/// </para>
/// </remarks>
public static class EventEndpoints
{
    /// <summary>The route prefix of the Event endpoints.</summary>
    public const string RoutePrefix = CatalogEndpoints.RoutePrefix + "/events";

    /// <summary>Maps the Event endpoints onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapEventEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        RouteGroupBuilder group = routes
            .MapGroup(RoutePrefix)
            .RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner);

        MapReadEndpoints(group);
        MapCommandEndpoints(group);

        return routes;
    }

    private static void MapReadEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/", async (
            HttpContext httpContext,
            IEventReader reader,
            string? status,
            System.DateOnly? startFrom,
            System.DateOnly? startTo,
            int? page = null,
            int? pageSize = null,
            string? sort = null,
            bool desc = false) =>
        {
            EventQuery query;
            try
            {
                query = EventContractMapper.ToQuery(status, startFrom, startTo, page, pageSize, sort, desc);
            }
            catch (CatalogContractFormatException exception)
            {
                return MalformedRequest(httpContext, exception.Message);
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            Page<EventView> result = await reader.ListAsync(query, actor, httpContext.RequestAborted).ConfigureAwait(false);
            return Microsoft.AspNetCore.Http.Results.Ok(
                CatalogContractMapper.ToPagedResponse(result, view => EventContractMapper.ToResponse(view, actor.Role)));
        });

        group.MapGet("/{id:guid}", async (HttpContext httpContext, IEventReader reader, Guid id) =>
        {
            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            EventView? view = await reader.GetAsync(id, actor, httpContext.RequestAborted).ConfigureAwait(false);
            if (view is null)
            {
                return CatalogResults.NotFound(httpContext, "No event matches the supplied id.");
            }

            // The read model's token is already a quoted strong ETag, so it is the header value as is.
            httpContext.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.ETag] = view.ETagToken;
            return Microsoft.AspNetCore.Http.Results.Ok(EventContractMapper.ToResponse(view, actor.Role));
        });
    }

    private static void MapCommandEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            CreateEventUseCase useCase,
            EventContract body) =>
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

            EventDetailsDraft draft;
            try
            {
                draft = EventContractMapper.ToDraft(body);
            }
            catch (CatalogContractFormatException exception)
            {
                return MalformedRequest(httpContext, exception.Message);
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);

            Result<Guid> result = await useCase
                .CreateAsync(draft, key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            return Microsoft.AspNetCore.Http.Results.Created($"{RoutePrefix}/{result.Value}", new { id = result.Value });
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapPatch("/{id:guid}", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            EditEventUseCase useCase,
            Guid id,
            EventContract body) =>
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

            if (!MutationHeaders.TryGetIfMatch(httpContext, out string? expectedVersion))
            {
                return MissingIfMatch(httpContext);
            }

            EventDetailsDraft draft;
            try
            {
                draft = EventContractMapper.ToDraft(body);
            }
            catch (CatalogContractFormatException exception)
            {
                return MalformedRequest(httpContext, exception.Message);
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);

            Result<byte[]> result = await useCase
                .EditAsync(new EditEventRequest(id, expectedVersion, draft), actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return ToNoContent(httpContext, result);
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        // A status change is open to Staff and Owner: the group's StaffOrOwner policy applies.
        group.MapPost("/{id:guid}/status", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            ChangeEventStatusUseCase useCase,
            Guid id,
            ChangeEventStatusContract body) =>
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

            if (!MutationHeaders.TryGetIfMatch(httpContext, out string? expectedVersion))
            {
                return MissingIfMatch(httpContext);
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);

            Result<byte[]> result = await useCase
                .ChangeAsync(new ChangeEventStatusRequest(id, expectedVersion, body.Status), actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return ToNoContent(httpContext, result);
        });
    }

    private static IResult ToNoContent(HttpContext httpContext, Result<byte[]> result)
    {
        if (result.IsFailure)
        {
            return CatalogResults.Problem(result.Error, httpContext);
        }

        httpContext.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.ETag] = ETag.Encode(result.Value);
        return Microsoft.AspNetCore.Http.Results.NoContent();
    }

    private static IResult MissingIfMatch(HttpContext httpContext) =>
        MalformedRequest(
            httpContext,
            "The 'If-Match' header is required to change a mutable record (optimistic concurrency).");

    private static IResult MalformedRequest(HttpContext httpContext, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), httpContext);
}
