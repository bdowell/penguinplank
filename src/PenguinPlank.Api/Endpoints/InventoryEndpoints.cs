using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Net.Http.Headers;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin <c>/api/v1/inventory</c> endpoints onto <see cref="IInventoryReader"/> and
/// <see cref="StockCommandUseCase"/> (requirements 2.7, 2.11, 2.12, 2.14, 15.1, 15.7).
/// </summary>
/// <remarks>
/// <para>
/// <b>Reads.</b> <c>GET /inventory/balances</c> and <c>GET /inventory/movements</c> run under the
/// <see cref="AuthorizationPolicyNames.StaffOrOwner"/> policy. Responses are built by
/// <see cref="InventoryContractMapper"/>, which copies an explicit allowlist of fields and withholds
/// cost from Staff. Each balance carries its row version as <c>eTag</c>. When a page holds exactly one
/// balance, that token is also sent as the <c>ETag</c> header.
/// </para>
/// <para>
/// <b>Commands.</b> Receipts, transfers, damage, and donations are open to Staff and Owner. Adjustments
/// are mapped under <see cref="AuthorizationPolicyNames.OwnerOnly"/>, so Staff is refused before the
/// handler runs. Each command validates the CSRF token, requires the <c>Idempotency-Key</c> header,
/// sets the authenticated actor on the scoped <see cref="IActorContextAccessor"/> so the audit
/// interceptor attributes the write, and then calls the use case, which owns idempotency and
/// validation. A replay of the same key and body returns the original movement id.
/// </para>
/// <para>
/// No endpoint updates or deletes a balance. A balance changes only as a side effect of a ledger
/// movement (requirement 2.14).
/// </para>
/// </remarks>
public static class InventoryEndpoints
{
    /// <summary>The route prefix of the inventory endpoints.</summary>
    public const string RoutePrefix = CatalogEndpoints.RoutePrefix + "/inventory";

    /// <summary>Maps the inventory endpoints onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder routes)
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
        group.MapGet("/balances", async (
            HttpContext httpContext,
            IInventoryReader reader,
            Guid? variantId,
            Guid? locationId,
            int? page = null,
            int? pageSize = null,
            string? sort = null,
            bool desc = false) =>
        {
            ActorContext actor = ResolveActor(httpContext);
            var query = new InventoryBalanceQuery
            {
                VariantId = variantId,
                LocationId = locationId,
                Page = CatalogQueryBinder.BuildPageRequest(page, pageSize, sort, desc),
            };

            Result<Page<InventoryBalanceView>> result = await reader
                .ListBalancesAsync(query, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            Page<InventoryBalanceView> balances = result.Value;
            if (balances.Items.Count == 1)
            {
                // The reader's token is already a quoted strong ETag (ETag.Encode), so it is the header
                // value as is; quoting it again would produce an invalid entity-tag.
                httpContext.Response.Headers[HeaderNames.ETag] = balances.Items[0].ETagToken;
            }

            return Microsoft.AspNetCore.Http.Results.Ok(
                InventoryContractMapper.ToPagedResponse(
                    balances,
                    view => InventoryContractMapper.ToResponse(view, actor.Role)));
        });

        group.MapGet("/available-stock", async (
            HttpContext httpContext,
            IInventoryReader reader,
            Guid? variantId) =>
        {
            if (variantId is not Guid id)
            {
                return MalformedRequest(httpContext, "A variant is required.");
            }

            Result<int> result = await reader
                .GetAvailableQuantityAsync(id, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.Ok(new AvailableStockResponse
                {
                    VariantId = id,
                    AvailableQuantity = result.Value,
                });
        });

        // The business holds stock only at the workshop, so screens send this Location without asking for one.
        group.MapGet("/workshop-location", async (HttpContext httpContext, IInventoryReader reader) =>
        {
            Guid? workshop = await reader.GetWorkshopLocationIdAsync(httpContext.RequestAborted).ConfigureAwait(false);
            return workshop is Guid id
                ? Microsoft.AspNetCore.Http.Results.Ok(new WorkshopLocationResponse { LocationId = id })
                : CatalogResults.Problem(new BusinessError(ErrorCode.NotFound, "There is no active Workshop location."), httpContext);
        });

        // Read-only item lookup (requirement 11). GET never creates a Sale or stock command, and the
        // response is staff-safe: no cost field exists on the contract. No match is a 200 with found=false.
        group.MapGet("/lookup", async (
            HttpContext httpContext,
            LookupItemUseCase useCase,
            string? code) =>
        {
            Result<LookupResult?> result = await useCase
                .LookupAsync(code, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            return Microsoft.AspNetCore.Http.Results.Ok(InventoryContractMapper.ToResponse(result.Value));
        });

        group.MapGet("/movements", async (
            HttpContext httpContext,
            IInventoryReader reader,
            Guid? variantId,
            Guid? locationId,
            string? movementType,
            DateTimeOffset? fromDate,
            DateTimeOffset? toDate,
            int? page = null,
            int? pageSize = null,
            string? sort = null,
            bool desc = false) =>
        {
            ActorContext actor = ResolveActor(httpContext);

            InventoryMovementQuery query;
            try
            {
                query = new InventoryMovementQuery
                {
                    VariantId = variantId,
                    LocationId = locationId,
                    MovementType = InventoryContractMapper.ParseMovementType(movementType),
                    FromDate = fromDate,
                    ToDate = toDate,
                    Page = CatalogQueryBinder.BuildPageRequest(page, pageSize, sort, desc),
                };
            }
            catch (CatalogContractFormatException exception)
            {
                return MalformedRequest(httpContext, exception.Message);
            }

            Result<Page<InventoryMovementView>> result = await reader
                .ListMovementsAsync(query, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            return Microsoft.AspNetCore.Http.Results.Ok(
                InventoryContractMapper.ToPagedResponse(
                    result.Value,
                    view => InventoryContractMapper.ToResponse(view, actor.Role)));
        });
    }

    private static void MapCommandEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/receipts", (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            StockCommandUseCase useCase,
            ReceiveStockContract body) =>
            RunCommandAsync(
                httpContext,
                antiforgery,
                actorAccessor,
                body,
                (key, actor, token) => useCase.ReceiveAsync(InventoryContractMapper.ToRequest(body), key, actor, token)));

        group.MapPost("/transfers", (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            StockCommandUseCase useCase,
            TransferStockContract body) =>
            RunCommandAsync(
                httpContext,
                antiforgery,
                actorAccessor,
                body,
                (key, actor, token) => useCase.TransferAsync(InventoryContractMapper.ToRequest(body), key, actor, token)));

        // Owner only: the extra policy is evaluated with the group's StaffOrOwner policy, so Staff
        // is refused with 403 before the handler (and before the CSRF check) runs.
        group.MapPost("/adjustments", (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            StockCommandUseCase useCase,
            AdjustStockContract body) =>
            RunCommandAsync(
                httpContext,
                antiforgery,
                actorAccessor,
                body,
                (key, actor, token) => useCase.AdjustAsync(InventoryContractMapper.ToRequest(body), key, actor, token)))
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapPost("/damage", (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            StockCommandUseCase useCase,
            DamageOrDonationContract body) =>
            RunCommandAsync(
                httpContext,
                antiforgery,
                actorAccessor,
                body,
                (key, actor, token) => useCase.RecordRemovalAsync(
                    InventoryContractMapper.ToRequest(body, MovementType.Damage), key, actor, token)));

        group.MapPost("/donations", (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            StockCommandUseCase useCase,
            DamageOrDonationContract body) =>
            RunCommandAsync(
                httpContext,
                antiforgery,
                actorAccessor,
                body,
                (key, actor, token) => useCase.RecordRemovalAsync(
                    InventoryContractMapper.ToRequest(body, MovementType.Donation), key, actor, token)));
    }

    private static async Task<IResult> RunCommandAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        IActorContextAccessor actorAccessor,
        object? body,
        System.Func<string, ActorContext, CancellationToken, Task<Result<Guid>>> command)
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

        // The audit interceptor reads the actor from the scoped accessor when the use case saves, so
        // set it from the authenticated principal before the command runs.
        ActorContext actor = ResolveActor(httpContext);
        actorAccessor.SetCurrent(actor);

        Result<Guid> result;
        try
        {
            result = await command(key!, actor, httpContext.RequestAborted).ConfigureAwait(false);
        }
        catch (CatalogContractFormatException exception)
        {
            return MalformedRequest(httpContext, exception.Message);
        }

        if (result.IsFailure)
        {
            return CatalogResults.Problem(result.Error, httpContext);
        }

        return Microsoft.AspNetCore.Http.Results.Json(
            new StockMovementCreatedResponse { MovementId = result.Value },
            statusCode: StatusCodes.Status201Created);
    }

    private static ActorContext ResolveActor(HttpContext httpContext) =>
        ActorContextResolver.Resolve(httpContext.User);

    private static IResult MalformedRequest(HttpContext httpContext, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), httpContext);
}
