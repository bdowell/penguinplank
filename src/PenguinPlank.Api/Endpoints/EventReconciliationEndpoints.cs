using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Api.Composition;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Sales;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin Event reconciliation endpoints onto <see cref="GetEventReconciliationUseCase"/>,
/// <see cref="RecordEventCountUseCase"/>, <see cref="ResolveEventVarianceUseCase"/> and <see cref="CloseEventUseCase"/>
/// (requirements 12.1 to 12.14).
/// </summary>
/// <remarks>
/// <para>
/// <c>GET /events/{id}/reconciliation</c> returns the per-variant lines and the stock still held at the Event Location,
/// and sends the Event's <c>ETag</c>. <c>POST /events/{id}/reconciliation/count</c> records an ending count. Both are
/// open to Staff and Owner, and the response carries no cost or profit field for either role.
/// </para>
/// <para>
/// <c>POST /events/{id}/reconciliation/resolve-variance</c> is mapped under the Owner-only policy, so Staff receive
/// <c>403</c> before the handler runs. <c>POST /events/{id}/close</c> is open to Staff and Owner. The use case refuses a
/// Staff close of an Event with a nonzero variance, and refuses any close while a variance is unresolved.
/// </para>
/// <para>
/// Every command requires an <c>Idempotency-Key</c>, validates the CSRF token, and sets the authenticated actor on the
/// scoped <see cref="IActorContextAccessor"/> so the audit interceptor attributes the write. None of them edits a
/// representation the client holds, so none takes <c>If-Match</c>. The close and each count read the Event row version
/// under a row lock, so they cannot overwrite a concurrent change. Each command answers <c>200</c> with the refreshed
/// reconciliation. All routes use the costly rate-limit policy, because every read recomputes the ledger totals.
/// </para>
/// </remarks>
public static class EventReconciliationEndpoints
{
    /// <summary>Maps the endpoints onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapEventReconciliationEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        RouteGroupBuilder group = routes
            .MapGroup(EventEndpoints.RoutePrefix)
            .RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner)
            .RequireRateLimiting(RateLimitingOptions.CostlyPolicyName);

        group.MapGet("/{id:guid}/reconciliation", async (
            HttpContext httpContext,
            GetEventReconciliationUseCase reader,
            Guid id) =>
        {
            Result<EventReconciliationView> result = await reader.GetAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, httpContext) : Ok(httpContext, result.Value);
        });

        group.MapPost("/{id:guid}/reconciliation/count", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            RecordEventCountUseCase useCase,
            GetEventReconciliationUseCase reader,
            Guid id,
            EventCountContract body) =>
        {
            IResult? rejection = await PrepareAsync(httpContext, antiforgery, body is null).ConfigureAwait(false);
            if (rejection is not null)
            {
                return rejection;
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);
            Result<Guid> result = await useCase
                .RecordAsync(
                    // PrepareAsync rejects a missing body, so the body is present here.
                    EventReconciliationContractMapper.ToRequest(id, body!),
                    KeyOf(httpContext),
                    actor,
                    httpContext.RequestAborted)
                .ConfigureAwait(false);
            return await RespondAsync(httpContext, reader, id, result).ConfigureAwait(false);
        });

        group.MapPost("/{id:guid}/reconciliation/resolve-variance", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            ResolveEventVarianceUseCase useCase,
            GetEventReconciliationUseCase reader,
            Guid id,
            ResolveVarianceContract body) =>
        {
            IResult? rejection = await PrepareAsync(httpContext, antiforgery, body is null).ConfigureAwait(false);
            if (rejection is not null)
            {
                return rejection;
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);
            Result<Guid> result = await useCase
                .ResolveAsync(
                    // PrepareAsync rejects a missing body, so the body is present here.
                    EventReconciliationContractMapper.ToRequest(id, body!),
                    KeyOf(httpContext),
                    actor,
                    httpContext.RequestAborted)
                .ConfigureAwait(false);
            return await RespondAsync(httpContext, reader, id, result).ConfigureAwait(false);
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapPost("/{id:guid}/close", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            CloseEventUseCase useCase,
            GetEventReconciliationUseCase reader,
            Guid id) =>
        {
            IResult? rejection = await PrepareAsync(httpContext, antiforgery, bodyMissing: false).ConfigureAwait(false);
            if (rejection is not null)
            {
                return rejection;
            }

            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);
            Result<Guid> result = await useCase
                .CloseAsync(new CloseEventRequest(id), KeyOf(httpContext), actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return await RespondAsync(httpContext, reader, id, result).ConfigureAwait(false);
        });

        return routes;
    }

    private static async Task<IResult?> PrepareAsync(HttpContext httpContext, IAntiforgery antiforgery, bool bodyMissing)
    {
        IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
        if (csrfFailure is not null)
        {
            return csrfFailure;
        }

        if (bodyMissing)
        {
            return MalformedRequest(httpContext, "A request body is required.");
        }

        return MutationHeaders.TryGetIdempotencyKey(httpContext, out _)
            ? null
            : MalformedRequest(
                httpContext,
                $"The '{MutationHeaders.IdempotencyKeyHeader}' header is required on a mutating request.");
    }

    private static string? KeyOf(HttpContext httpContext) =>
        MutationHeaders.TryGetIdempotencyKey(httpContext, out string? key) ? key : null;

    private static async Task<IResult> RespondAsync(
        HttpContext httpContext,
        GetEventReconciliationUseCase reader,
        Guid eventId,
        Result<Guid> commandResult)
    {
        if (commandResult.IsFailure)
        {
            return CatalogResults.Problem(commandResult.Error, httpContext);
        }

        Result<EventReconciliationView> view = await reader.GetAsync(eventId, httpContext.RequestAborted).ConfigureAwait(false);
        return view.IsFailure ? CatalogResults.Problem(view.Error, httpContext) : Ok(httpContext, view.Value);
    }

    private static IResult Ok(HttpContext httpContext, EventReconciliationView view)
    {
        httpContext.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.ETag] = ETag.Encode(view.RowVersion);
        return Microsoft.AspNetCore.Http.Results.Ok(EventReconciliationContractMapper.ToResponse(view));
    }

    private static IResult MalformedRequest(HttpContext httpContext, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), httpContext);
}
