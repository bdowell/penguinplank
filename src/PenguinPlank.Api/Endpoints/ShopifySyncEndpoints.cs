using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Api.Composition;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Contracts.ShopifySync;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// The manual, read-only Shopify sync endpoints. Both are Owner only. Credentials stay on the server: the request
/// carries only the connection id, and no response holds a token.
/// </summary>
public static class ShopifySyncEndpoints
{
    /// <summary>The route prefix of the Shopify sync endpoints.</summary>
    public const string RoutePrefix = "/api/v1/shopify-sync/connections";

    /// <summary>Maps the Shopify sync endpoints.</summary>
    /// <param name="routes">The route builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IEndpointRouteBuilder MapShopifySyncEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        RouteGroupBuilder group = routes
            .MapGroup(RoutePrefix)
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .WithTags("Shopify sync")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/{connectionId:guid}", SyncAsync)
            .RequireRateLimiting(RateLimitingOptions.CostlyPolicyName)
            .WithSummary("Run a manual Shopify sync")
            .WithDescription(
                "Reads products, variants, and available inventory by location from Shopify (read-only). Catalog changes are "
                + "returned as an import preview to review and apply; stock for variants already in the catalog is updated to match "
                + "Shopify. Owner only. Send the antiforgery token in the X-CSRF-TOKEN header. Errors: Validation, NotFound, ShopifySyncFailed.")
            .Produces<ShopifySyncResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        group.MapGet("/{connectionId:guid}", GetStatusAsync)
            .WithSummary("Get the last successful Shopify sync time")
            .WithDescription("Returns when a Shopify sync last finished without failures. Owner only.")
            .Produces<ShopifySyncStatusResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return routes;
    }

    private static async Task<IResult> SyncAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        SyncShopifyCatalogUseCase useCase,
        Guid connectionId,
        ShopifySyncContract? body)
    {
        IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
        if (csrfFailure is not null)
        {
            return csrfFailure;
        }

        Result<ShopifySyncResult> result = await useCase
            .ExecuteAsync(
                new SyncShopifyCatalogRequest(connectionId, body?.UnitOfMeasure),
                ActorContextResolver.Resolve(httpContext.User),
                httpContext.RequestAborted)
            .ConfigureAwait(false);
        if (result.IsFailure)
        {
            return CatalogResults.Problem(result.Error, httpContext);
        }

        ShopifySyncResult value = result.Value;
        return Microsoft.AspNetCore.Http.Results.Ok(new ShopifySyncResponse
        {
            PreviewId = value.PreviewId,
            ProductsFetched = value.ProductsFetched,
            VariantsFetched = value.VariantsFetched,
            VariantsLinked = value.VariantsLinked,
            StockLevelsUpdated = value.StockLevelsUpdated,
            VariantsAwaitingImport = value.VariantsAwaitingImport,
            SerializedVariantsSkipped = value.SerializedVariantsSkipped,
            FailedCount = value.FailedCount,
            LastSuccessfulSyncUtc = value.LastSuccessfulSyncUtc,
        });
    }

    private static async Task<IResult> GetStatusAsync(HttpContext httpContext, ISyncHistoryStore historyStore, Guid connectionId)
    {
        SyncHistorySummary? summary = await historyStore
            .GetSummaryAsync(connectionId, httpContext.RequestAborted)
            .ConfigureAwait(false);
        return summary is null
            ? CatalogResults.Problem(new BusinessError(ErrorCode.NotFound, "The Shopify connection was not found."), httpContext)
            : Microsoft.AspNetCore.Http.Results.Ok(new ShopifySyncStatusResponse
            {
                ConnectionId = connectionId,
                LastSuccessfulSyncUtc = summary.LastSuccessAtUtc,
            });
    }
}
