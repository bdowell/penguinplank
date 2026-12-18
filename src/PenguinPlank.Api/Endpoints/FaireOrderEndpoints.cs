using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Api.Composition;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>Owner-only catalog and mapping endpoints for Faire and Etsy packing slips. None of them read or write Shopify.</summary>
public static class FaireOrderEndpoints
{
    public static IEndpointRouteBuilder MapFaireOrderEndpoints(this IEndpointRouteBuilder routes)
    {
        RouteGroupBuilder group = routes.MapGroup("/api/v1/faire-orders").RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);
        group.MapGet("/", async (IFaireOrderCatalog catalog, HttpContext context) =>
        {
            IReadOnlyList<FaireOrderView> orders = await catalog.ListAsync(context.RequestAborted).ConfigureAwait(false);
            return Results.Ok(orders.Select(order => new FaireOrderResponse(order.Id, order.OrderNumber, order.OrderDate, order.ShipDate,
                [.. order.Lines.Select(line => new FaireOrderLineResponse(line.Id, line.Sku, line.Description, line.Quantity,
                    line.UnitPrice, line.VariantId, line.VariantLabel, line.ETag, line.ProductDescription,
                    line.MatchedSku, line.SkuVariantId, line.SkuVariantLabel, line.MatchVerified))],
                order.ETag, order.ShopifyOrderReference, order.ShippedAtUtc, order.RetailerName, order.RetailerNameSetManually, order.Source)));
        });
        group.MapGet("/{orderId:guid}/removal-info", async (Guid orderId, IFaireOrderCatalog catalog, HttpContext context) =>
        {
            Result<OrderRemovalInfo> result = await catalog.GetRemovalInfoAsync(orderId, context.RequestAborted).ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, context);
            }

            OrderRemovalInfo info = result.Value;
            return Results.Ok(new OrderRemovalInfoResponse(
                info.CanRemove,
                info.HasWorkshopHistory,
                info.HasFulfillmentHistory,
                info.IsExcluded,
                info.Marketplace,
                info.OrderNumber,
                info.AffectedUnits,
                [.. info.AffectedVariants.Select(v => new VariantImpactResponse(v.Name, v.Units))]));
        }).WithSummary("Get removal eligibility and planning impact for an order");
        group.MapDelete("/{orderId:guid}", RemoveOrderAsync)
            .WithSummary("Remove an order from Plank HQ; optionally exclude it to prevent re-import");
        group.MapPut("/{orderId:guid}/retailer", (
            Guid orderId, FaireRetailerNameContract body, HttpContext context, IAntiforgery antiforgery, IFaireOrderCatalog catalog) =>
            WithIfMatchAsync(context, antiforgery, eTag => catalog.SetRetailerNameAsync(orderId, body?.RetailerName, eTag, context.RequestAborted)))
            .WithSummary("Set an order's retailer name by hand, or clear it with a blank name");

        // Deadlines of open orders for every signed-in role: order number, retailer, ship-by date and units only.
        routes.MapGet("/api/v1/order-deadlines", async (IFaireOrderCatalog catalog, HttpContext context) =>
        {
            IReadOnlyList<OrderDeadlineView> deadlines = await catalog.ListOpenDeadlinesAsync(context.RequestAborted).ConfigureAwait(false);
            return Results.Ok(deadlines.Select(item => new OrderDeadlineResponse(item.OrderId, item.Channel, item.OrderNumber, item.RetailerName, item.ShipDate, item.OrderedUnits)));
        }).RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner);
        group.MapPut("/lines/{lineId:guid}/verify-match", (Guid lineId, HttpContext context, IAntiforgery antiforgery, IFaireOrderCatalog catalog) =>
            WithIfMatchAsync(context, antiforgery, eTag => catalog.VerifyLineMatchAsync(lineId, eTag, context.RequestAborted)))
            .WithSummary("Confirm a match whose catalog SKU differs from the packing slip");
        group.MapPut("/{orderId:guid}/shopify-link", (
            Guid orderId, FaireShopifyLinkContract body, HttpContext context, IAntiforgery antiforgery, IFaireOrderCatalog catalog) =>
            WithIfMatchAsync(context, antiforgery, eTag => catalog.LinkShopifyOrderAsync(orderId, body?.ShopifyOrderReference, eTag, context.RequestAborted)))
            .WithSummary("Link a Faire order to the Shopify order it was entered as, or remove the link with a blank reference");
        group.MapPut("/{orderId:guid}/status", (
            Guid orderId, FaireOrderStatusContract body, HttpContext context, IAntiforgery antiforgery, IFaireOrderCatalog catalog) =>
            WithIfMatchAsync(context, antiforgery, eTag => catalog.SetShippedAsync(orderId, body?.Shipped ?? false, eTag, context.RequestAborted)))
            .WithSummary("Mark a Faire order shipped, or reopen it");
        group.MapPost("/", ImportAsync).RequireRateLimiting(RateLimitingOptions.CostlyPolicyName);
        group.MapPost("/refresh", async (HttpContext context, IAntiforgery antiforgery, IFaireOrderSync sync) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            Result<FaireOrderRefreshResult> result = await sync.RefreshAsync(ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, context)
                : Results.Ok(new { result.Value.NewOrders, result.Value.UpdatedOrders });
        }).WithSummary("Manually refresh Faire orders from the API");
        group.MapGet("/sync-status", async (IFaireOrderSync sync, HttpContext context) =>
        {
            FaireOrderSyncStatus status = await sync.GetSyncStatusAsync(context.RequestAborted).ConfigureAwait(false);
            return Results.Ok(new
            {
                status.LastSuccessfulSyncUtc,
                status.LastAttemptUtc,
                status.LastErrorMessage
            });
        }).WithSummary("Get the current Faire order synchronization status");
        group.MapPut("/lines/{lineId:guid}", async (
            Guid lineId, FaireLineMappingContract body, HttpContext context, IAntiforgery antiforgery, IFaireOrderCatalog catalog) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            if (!MutationHeaders.TryGetIfMatch(context, out string? eTag))
            {
                return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The If-Match header is required."), context);
            }

            Result result = await catalog.MapLineAsync(lineId, body.VariantId, eTag, context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        });
        group.MapPost("/{orderId:guid}/exclude", ExcludeOrderAsync)
            .WithSummary("Exclude an order from production planning");
        group.MapPost("/{orderId:guid}/restore", RestoreOrderAsync)
            .WithSummary("Restore an excluded order to active planning");
        return routes;
    }

    private static async Task<IResult> ExcludeOrderAsync(
        Guid orderId,
        ExcludeOrderRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IFaireOrderCatalog catalog)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!MutationHeaders.TryGetIfMatch(context, out string? eTag))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The If-Match header is required."), context);
        }

        Result<Guid> result = await catalog.ExcludeOrderAsync(orderId, eTag, request?.Reason, context.RequestAborted).ConfigureAwait(false);
        return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
    }

    private static async Task<IResult> RestoreOrderAsync(
        Guid orderId,
        HttpContext context,
        IAntiforgery antiforgery,
        IFaireOrderCatalog catalog)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!MutationHeaders.TryGetIfMatch(context, out string? eTag))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The If-Match header is required."), context);
        }

        Result<Guid> result = await catalog.RestoreOrderAsync(orderId, eTag, context.RequestAborted).ConfigureAwait(false);
        return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
    }

    // The shared shape of the order and line commands: antiforgery, a required If-Match version, then 204 or a problem.
    private static async Task<IResult> WithIfMatchAsync(HttpContext context, IAntiforgery antiforgery, Func<string, Task<Result>> command)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!MutationHeaders.TryGetIfMatch(context, out string? eTag))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The If-Match header is required."), context);
        }

        Result result = await command(eTag).ConfigureAwait(false);
        return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
    }

    private static async Task<IResult> ImportAsync(HttpContext context, IAntiforgery antiforgery, ImportFaireOrder importer)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!MutationHeaders.TryGetIdempotencyKey(context, out string? key))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "An idempotency key is required."), context);
        }

        const int maxBytes = 5_000_000;
        if (context.Request.ContentLength > maxBytes)
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.ImportFileRejected, "The PDF must be no larger than 5 MB."), context);
        }

        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted).ConfigureAwait(false)) != 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return CatalogResults.Problem(new BusinessError(ErrorCode.ImportFileRejected, "The PDF must be no larger than 5 MB."), context);
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
        }

        bool replace = string.Equals(context.Request.Query["replaceRetailerName"], "true", StringComparison.OrdinalIgnoreCase);
        Result<FaireImportOutcome> result = await importer
            .ExecuteAsync(buffer.ToArray(), replace, key, ActorContextResolver.Resolve(context.User), context.RequestAborted)
            .ConfigureAwait(false);
        return result.IsFailure
            ? CatalogResults.Problem(result.Error, context)
            : Results.Ok(new FaireImportResponse(result.Value.OrderId, result.Value.AlreadyCataloged, result.Value.RetailerNameUpdated));
    }

    private static async Task<IResult> RemoveOrderAsync(
        Guid orderId,
        HttpContext context,
        IAntiforgery antiforgery,
        IFaireOrderCatalog catalog)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!MutationHeaders.TryGetIfMatch(context, out string? eTag))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The If-Match header is required."), context);
        }

        bool exclude = string.Equals(context.Request.Query["exclude"], "true", StringComparison.OrdinalIgnoreCase);
        Result<Guid> result = await catalog.RemoveOrderAsync(orderId, eTag, exclude, context.RequestAborted).ConfigureAwait(false);
        return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
    }
}
