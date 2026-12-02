using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Sales;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin <c>/api/v1/sales</c> endpoints onto <see cref="RecordSaleUseCase"/> and <see cref="ISaleReader"/>
/// (requirements 9.1 to 9.15, 12.10).
/// </summary>
/// <remarks>
/// <para>
/// <c>POST /sales</c> records a sale and requires an <c>Idempotency-Key</c>. It is open to Staff and Owner, because
/// sales are made at the market. The command validates the CSRF token and sets the authenticated actor on the scoped
/// <see cref="IActorContextAccessor"/>, so the audit interceptor attributes the write. It answers <c>201</c> with the
/// stored sale. A retry with the same key and payload answers <c>201</c> with the same sale and the same movement.
/// </para>
/// <para>
/// <c>GET /sales/{id}</c> returns the sale to Staff and Owner. The response is built from an allowlist: it carries
/// prices, discounts, and tax, and the cost property only for an Owner and only once a cost is known.
/// </para>
/// <para>
/// <c>POST /sales/{id}/returns</c> records a return against one sale line under <see cref="RecordReturnUseCase"/>
/// (requirements 10.1 to 10.7, 10.13). It requires an <c>Idempotency-Key</c>, is open to Staff and Owner, and answers
/// <c>201</c> with the stored return, whose shape has no cost field. A retry with the same key and payload answers
/// <c>201</c> with the same return. The <c>Location</c> header names the sale, because returns have no read route.
/// </para>
/// <para>
/// <c>POST /sales/{id}/reversal</c> reverses a whole sale under <see cref="ReverseSaleUseCase"/> (requirements 10.8 to
/// 10.13). It is mapped under the Owner-only policy, so Staff receive <c>403</c> before the handler runs. It requires an
/// <c>Idempotency-Key</c>, takes an optional <c>reason</c> body, and answers <c>201</c> with the stored reversal. A
/// second reversal answers <c>409</c>. The <c>Location</c> header names the reversal sale, which <c>GET /sales/{id}</c>
/// reads.
/// </para>
/// </remarks>
public static class SalesEndpoints
{
    /// <summary>The route prefix of the sale endpoints.</summary>
    public const string RoutePrefix = CatalogEndpoints.RoutePrefix + "/sales";

    private static readonly System.TimeZoneInfo s_businessZone =
        System.TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);

    /// <summary>Maps the sale endpoints onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapSalesEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        RouteGroupBuilder group = routes
            .MapGroup(RoutePrefix)
            .RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner);

        group.MapGet("/{id:guid}", async (HttpContext httpContext, ISaleReader reader, Guid id) =>
        {
            ActorContext actor = ActorContextResolver.Resolve(httpContext.User);
            SaleView? view = await reader.GetAsync(id, actor, httpContext.RequestAborted).ConfigureAwait(false);
            return view is null
                ? CatalogResults.NotFound(httpContext, "No sale matches the supplied id.")
                : Microsoft.AspNetCore.Http.Results.Ok(SaleContractMapper.ToResponse(view, actor.Role, s_businessZone));
        });

        group.MapPost("/", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            RecordSaleUseCase useCase,
            ISaleReader reader,
            SaleContract body) =>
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
                .RecordAsync(SaleContractMapper.ToRequest(body, s_businessZone), key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            SaleView? view = await reader.GetAsync(result.Value, actor, httpContext.RequestAborted).ConfigureAwait(false);
            return view is null
                ? CatalogResults.NotFound(httpContext, "The recorded sale could not be read back.")
                : Microsoft.AspNetCore.Http.Results.Created(
                    $"{RoutePrefix}/{result.Value}",
                    SaleContractMapper.ToResponse(view, actor.Role, s_businessZone));
        });

        group.MapPost("/{id:guid}/returns", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            RecordReturnUseCase useCase,
            ISaleReturnReader reader,
            Guid id,
            SaleReturnContract body) =>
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
                .RecordAsync(SaleContractMapper.ToRequest(id, body), key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            SaleReturnView? view = await reader.GetAsync(result.Value, httpContext.RequestAborted).ConfigureAwait(false);
            return view is null
                ? CatalogResults.NotFound(httpContext, "The recorded return could not be read back.")
                : Microsoft.AspNetCore.Http.Results.Created(
                    $"{RoutePrefix}/{id}",
                    SaleContractMapper.ToResponse(view, s_businessZone));
        });

        group.MapPost("/{id:guid}/reversal", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            ReverseSaleUseCase useCase,
            ISaleReversalReader reader,
            Guid id,
            SaleReversalContract? body) =>
        {
            IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
            if (csrfFailure is not null)
            {
                return csrfFailure;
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
                .ReverseAsync(new ReverseSaleRequest { SaleId = id, Reason = body?.Reason }, key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            SaleReversalView? view = await reader.GetAsync(result.Value, httpContext.RequestAborted).ConfigureAwait(false);
            return view is null
                ? CatalogResults.NotFound(httpContext, "The recorded reversal could not be read back.")
                : Microsoft.AspNetCore.Http.Results.Created(
                    $"{RoutePrefix}/{result.Value}",
                    SaleContractMapper.ToResponse(view, s_businessZone));
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        return routes;
    }

    private static IResult MalformedRequest(HttpContext httpContext, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), httpContext);
}
