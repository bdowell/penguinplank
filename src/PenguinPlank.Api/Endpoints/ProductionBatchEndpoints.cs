using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Production;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin <c>/api/v1/production-batches</c> endpoints onto <see cref="IProductionBatchReader"/>,
/// <see cref="CreateBatchUseCase"/>, <see cref="BatchLineProgressUseCase"/> and <see cref="CompleteBatchUseCase"/>
/// (requirements 3.3 to 3.9, 4.12, 5.9, 15.4).
/// </summary>
/// <remarks>
/// <c>GET /production-batches</c> lists with status, priority, target-date range and variant filters, a stable
/// sort and paging; <c>GET /production-batches/{id}</c> returns a batch with its lines and sublots and sends its
/// <c>ETag</c>; <c>GET /production-batches/{id}/lines/{lineId}/history</c> returns the StageHistory of a line or
/// sublot, oldest entry first. Reads are open to Staff and Owner.
/// <para>
/// <c>POST /production-batches</c> is Owner only, so Staff is refused before a handler runs. It validates the
/// CSRF token, requires an <c>Idempotency-Key</c>, and sets the authenticated actor on the scoped
/// <see cref="IActorContextAccessor"/> so the audit interceptor attributes the write. A retry with the same key
/// and body returns the original batch identifier with <c>201 Created</c>.
/// </para>
/// </remarks>
public static class ProductionBatchEndpoints
{
    /// <summary>The route prefix of the batch endpoints.</summary>
    public const string RoutePrefix = CatalogEndpoints.RoutePrefix + "/production-batches";

    /// <summary>Maps the batch endpoints onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapProductionBatchEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        RouteGroupBuilder group = routes
            .MapGroup(RoutePrefix)
            .RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner);

        MapReadEndpoints(group);

        group.MapPost("/", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            CreateBatchUseCase useCase,
            CreateBatchContract body) =>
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
                .CreateAsync(ProductionBatchContractMapper.ToRequest(body), key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            return Microsoft.AspNetCore.Http.Results.Created($"{RoutePrefix}/{result.Value}", new { id = result.Value });
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        // Completion is open to Staff and Owner: the group's StaffOrOwner policy applies. It needs an
        // Idempotency-Key, not an If-Match: the batch's completion token and the database's row-version check
        // decide a race, and a retry replays the recorded outcome.
        group.MapPost("/{id:guid}/complete", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            CompleteBatchUseCase useCase,
            Guid id,
            CompleteBatchContract body) =>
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

            Result<BatchCompletionResult> result = await useCase
                .CompleteAsync(ProductionBatchContractMapper.ToRequest(body, id), key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            httpContext.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.ETag] = result.Value.ETag;
            return Microsoft.AspNetCore.Http.Results.Ok(ProductionBatchContractMapper.ToResponse(result.Value));
        });

        group.MapPut("/{id:guid}/plan", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            UpdateBatchPlanUseCase useCase,
            Guid id,
            UpdateBatchPlanContract body) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            MutationHeaders.TryGetIfMatch(httpContext, out string? expectedVersion);
            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);
            Result result = await useCase
                .UpdateAsync(id, new UpdateBatchPlanRequest(body?.EventId, body?.TargetDate), expectedVersion, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.NoContent();
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .WithSummary("Link a stock batch to an event and set or clear its production deadline");

        group.MapPost("/{id:guid}/cancel", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            BatchRemovalUseCase useCase,
            Guid id,
            CancelBatchContract body) =>
        {
            IResult? rejected = await CheckRemovalRequestAsync(httpContext, antiforgery, requiresBody: true, body).ConfigureAwait(false);
            if (rejected is not null)
            {
                return rejected;
            }

            MutationHeaders.TryGetIfMatch(httpContext, out string? expectedVersion);
            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);
            Result result = await useCase
                .CancelAsync(id, expectedVersion, body.Reason, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.NoContent();
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapDelete("/{id:guid}", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            BatchRemovalUseCase useCase,
            Guid id) =>
        {
            IResult? rejected = await CheckRemovalRequestAsync(httpContext, antiforgery, requiresBody: false, body: null).ConfigureAwait(false);
            if (rejected is not null)
            {
                return rejected;
            }

            MutationHeaders.TryGetIfMatch(httpContext, out string? expectedVersion);
            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            actorAccessor.SetCurrent(actor);
            Result result = await useCase
                .DeleteAsync(id, expectedVersion, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.NoContent();
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        MapLineEndpoints(group);

        return routes;
    }

    private static void MapReadEndpoints(RouteGroupBuilder group)
    {
        // Reads run under the group's StaffOrOwner policy. The models carry no cost field (requirement 15.2).
        group.MapGet("/", async (
            HttpContext httpContext,
            IProductionBatchReader reader,
            string? status,
            int? priority,
            DateOnly? targetFrom,
            DateOnly? targetTo,
            Guid? variantId,
            int? page = null,
            int? pageSize = null,
            string? sort = null,
            bool desc = false,
            Guid? sourceOrderId = null,
            bool inProgressForOrders = false,
            bool open = false) =>
        {
            ProductionBatchQuery query;
            try
            {
                query = ProductionBatchContractMapper.ToQuery(
                    status,
                    priority,
                    targetFrom,
                    targetTo,
                    variantId,
                    page,
                    pageSize,
                    sort,
                    desc,
                    sourceOrderId,
                    inProgressForOrders,
                    open);
            }
            catch (CatalogContractFormatException exception)
            {
                return MalformedRequest(httpContext, exception.Message);
            }

            Page<ProductionBatchView> result = await reader.ListAsync(query, httpContext.RequestAborted).ConfigureAwait(false);
            return Microsoft.AspNetCore.Http.Results.Ok(
                CatalogContractMapper.ToPagedResponse(result, view => ProductionBatchContractMapper.ToResponse(view)));
        });

        group.MapGet("/{id:guid}", async (HttpContext httpContext, IProductionBatchReader reader, Guid id) =>
        {
            ProductionBatchDetailView? view = await reader.GetAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
            if (view is null)
            {
                return CatalogResults.NotFound(httpContext, "No production batch matches the supplied id.");
            }

            // The read model's token is already a quoted strong ETag, so it is the header value as is.
            httpContext.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.ETag] = view.ETagToken;
            return Microsoft.AspNetCore.Http.Results.Ok(ProductionBatchContractMapper.ToResponse(view));
        });

        group.MapGet("/{id:guid}/lines/{lineId:guid}/history", async (
            HttpContext httpContext,
            IProductionBatchReader reader,
            Guid id,
            Guid lineId) =>
        {
            IReadOnlyList<StageHistoryEntryView>? entries = await reader
                .GetStageHistoryAsync(id, lineId, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (entries is null)
            {
                return CatalogResults.NotFound(httpContext, "No batch line matches the supplied ids.");
            }

            return Microsoft.AspNetCore.Http.Results.Ok(
                entries.Select(entry => ProductionBatchContractMapper.ToResponse(entry)).ToArray());
        });
    }

    private static void MapLineEndpoints(RouteGroupBuilder group)
    {
        // Stage moves and splits are open to Staff and Owner: the group's StaffOrOwner policy applies. Only the
        // correction adds the Owner-only policy, and the use case re-checks the role.
        group.MapPost("/{id:guid}/lines/{lineId:guid}/transition", (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            BatchLineProgressUseCase useCase,
            Guid id,
            Guid lineId,
            StageTransitionContract body) =>
            RunLineCommandAsync(httpContext, antiforgery, actorAccessor, body, async (expectedVersion, actor) =>
            {
                Result<LineProgressResult> result = await useCase
                    .TransitionAsync(
                        ProductionBatchContractMapper.ToRequest(body, id, lineId, expectedVersion),
                        actor,
                        httpContext.RequestAborted)
                    .ConfigureAwait(false);
                return ToProgressResult(httpContext, result);
            }));
        group.MapPost("/{id:guid}/lines/{lineId:guid}/correction", (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            BatchLineProgressUseCase useCase,
            Guid id,
            Guid lineId,
            StageCorrectionContract body) =>
            RunLineCommandAsync(httpContext, antiforgery, actorAccessor, body, async (expectedVersion, actor) =>
            {
                Result<LineProgressResult> result = await useCase
                    .CorrectAsync(
                        ProductionBatchContractMapper.ToRequest(body, id, lineId, expectedVersion),
                        actor,
                        httpContext.RequestAborted)
                    .ConfigureAwait(false);
                return ToProgressResult(httpContext, result);
            })).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);
        group.MapPost("/{id:guid}/lines/{lineId:guid}/split", (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            BatchLineProgressUseCase useCase,
            Guid id,
            Guid lineId,
            SplitLineContract body) =>
            RunLineCommandAsync(httpContext, antiforgery, actorAccessor, body, async (expectedVersion, actor) =>
            {
                Result<SplitLineResult> result = await useCase
                    .SplitAsync(
                        ProductionBatchContractMapper.ToRequest(body, id, lineId, expectedVersion),
                        actor,
                        httpContext.RequestAborted)
                    .ConfigureAwait(false);
                return result.IsFailure
                    ? CatalogResults.Problem(result.Error, httpContext)
                    : Microsoft.AspNetCore.Http.Results.Ok(ProductionBatchContractMapper.ToResponse(result.Value));
            }));
    }

    /// <summary>
    /// The shared envelope of the line commands: CSRF, body and <c>If-Match</c> checks, then the actor is set on
    /// the scoped accessor so the audit interceptor attributes the write.
    /// </summary>
    private static async Task<IResult> RunLineCommandAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        IActorContextAccessor actorAccessor,
        object? body,
        Func<string, ActorContext, Task<IResult>> execute)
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
            return MalformedRequest(
                httpContext,
                "The 'If-Match' header is required to change a mutable record (optimistic concurrency).");
        }

        ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
        actorAccessor.SetCurrent(actor);
        return await execute(expectedVersion!, actor).ConfigureAwait(false);
    }

    private static IResult ToProgressResult(HttpContext httpContext, Result<LineProgressResult> result)
    {
        if (result.IsFailure)
        {
            return CatalogResults.Problem(result.Error, httpContext);
        }

        httpContext.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.ETag] = result.Value.ETag;
        return Microsoft.AspNetCore.Http.Results.Ok(ProductionBatchContractMapper.ToResponse(result.Value));
    }
    // Cancel and delete change a whole batch, so they need the CSRF token and the batch version the Owner saw.
    private static async Task<IResult?> CheckRemovalRequestAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        bool requiresBody,
        object? body)
    {
        IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
        if (csrfFailure is not null)
        {
            return csrfFailure;
        }

        if (requiresBody && body is null)
        {
            return MalformedRequest(httpContext, "A request body is required.");
        }

        return MutationHeaders.TryGetIfMatch(httpContext, out _)
            ? null
            : MalformedRequest(
                httpContext,
                "The 'If-Match' header is required to change a mutable record (optimistic concurrency).");
    }

    private static IResult MalformedRequest(HttpContext httpContext, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), httpContext);
}
