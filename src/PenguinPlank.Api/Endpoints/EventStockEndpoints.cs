using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Markets;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin pack, check, return-stock and cancel endpoints onto <see cref="PackEventItemUseCase"/>,
/// <see cref="CheckPackingItemUseCase"/>, <see cref="ReturnEventStockUseCase"/> and <see cref="CancelEventUseCase"/>
/// (requirements 8.1 to 8.12).
/// </summary>
/// <remarks>
/// <para>
/// <b>Commands.</b> <c>POST /packing-items/{id}/pack</c>, <c>POST /events/{id}/return-stock</c> and
/// <c>POST /events/{id}/cancel</c> require an <c>Idempotency-Key</c>. <c>POST /packing-items/{id}/check</c> requires
/// <c>If-Match</c> and records checklist state only. All four are open to Staff and Owner, because packing and
/// loading happen at the workshop and the market. Every command validates the CSRF token and sets the authenticated
/// actor on the scoped <see cref="IActorContextAccessor"/> so the audit interceptor attributes the write.
/// </para>
/// <para>
/// <b>Results.</b> Pack and return-stock answer <c>200</c> with the Transfer movement identifier. A successful check
/// answers <c>204</c> with the new <c>ETag</c>. Cancel answers <c>200</c> with whether the Event is canceled and the
/// stock still to return.
/// </para>
/// </remarks>
public static class EventStockEndpoints
{
    /// <summary>The route prefix of the packing item command endpoints.</summary>
    public const string PackingItemRoutePrefix = CatalogEndpoints.RoutePrefix + "/packing-items";

    /// <summary>Maps the endpoints onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapEventStockEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        MapPackingItemEndpoints(routes.MapGroup(PackingItemRoutePrefix).RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner));
        MapEventEndpoints(routes.MapGroup(EventEndpoints.RoutePrefix).RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner));

        return routes;
    }

    private static void MapPackingItemEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/{id:guid}/pack", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            PackEventItemUseCase useCase,
            Guid id,
            PackItemContract body) =>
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
                .PackAsync(EventStockContractMapper.ToRequest(id, body), key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.Ok(new StockTransferResponse { MovementId = result.Value });
        });

        group.MapPost("/{id:guid}/check", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            CheckPackingItemUseCase useCase,
            Guid id,
            CheckPackingItemContract body) =>
        {
            IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
            if (csrfFailure is not null)
            {
                return csrfFailure;
            }

            if (body?.IsChecked is not bool isChecked)
            {
                return MalformedRequest(httpContext, "The 'isChecked' field is required.");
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
                .CheckAsync(
                    new CheckPackingItemRequest(id, expectedVersion, isChecked, body.PackedQuantity),
                    actor,
                    httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            httpContext.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.ETag] = ETag.Encode(result.Value);
            return Microsoft.AspNetCore.Http.Results.NoContent();
        });
    }

    private static void MapEventEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/{id:guid}/return-stock", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            ReturnEventStockUseCase useCase,
            Guid id,
            ReturnStockContract body) =>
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
                .ReturnAsync(EventStockContractMapper.ToRequest(id, body), key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.Ok(new StockTransferResponse { MovementId = result.Value });
        });

        group.MapPost("/{id:guid}/cancel", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            CancelEventUseCase useCase,
            Guid id) =>
        {
            IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
            if (csrfFailure is not null)
            {
                return csrfFailure;
            }

            if (!MutationHeaders.TryGetIdempotencyKey(httpContext, out string? key))
            {
                return MissingIdempotencyKey(httpContext);
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);

            Result<EventCancellationOutcome> result = await useCase
                .CancelAsync(new CancelEventRequest(id), key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.Ok(EventStockContractMapper.ToResponse(id, result.Value));
        });
    }

    private static IResult MissingIdempotencyKey(HttpContext httpContext) =>
        MalformedRequest(
            httpContext,
            $"The '{MutationHeaders.IdempotencyKeyHeader}' header is required on a mutating request.");

    private static IResult MalformedRequest(HttpContext httpContext, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), httpContext);
}
