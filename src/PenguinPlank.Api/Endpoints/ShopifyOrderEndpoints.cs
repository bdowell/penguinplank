using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// The local snapshot of open Shopify orders for Order Planning, its refresh and the owner's planning edits. Nothing here
/// changes Shopify: a refresh only reads, and dates, matches and duplicate decisions are stored locally.
/// </summary>
public static class ShopifyOrderEndpoints
{
    /// <summary>Maps the Shopify order endpoints.</summary>
    /// <param name="routes">The route builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IEndpointRouteBuilder MapShopifyOrderEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        RouteGroupBuilder group = routes.MapGroup("/api/v1/fulfillment/shopify-orders")
            .WithTags("Fulfillment")
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapGet("/", async (HttpContext context, ShopifyOrderService service) =>
            Results.Ok(ToResponse(await service.GetPlanningAsync(context.RequestAborted).ConfigureAwait(false))))
            .WithSummary("Read the Shopify order snapshot for planning")
            .WithDescription("Returns the open Shopify orders from the last successful refresh, with their lines, review flags, the reserved units Shopify holds for them that are physically on hand, and when orders were last read. Owner only. Read-only.");

        group.MapPost("/refresh", async (HttpContext context, IAntiforgery antiforgery, ShopifyOrderService service) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            Result<ShopifyOrderRefreshResult> result = await service.RefreshAsync(ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, context)
                : Results.Ok(new ShopifyOrderRefreshResponse(result.Value.OpenOrders, result.Value.Closed, result.Value.Note));
        })
            .WithSummary("Read open Shopify orders again")
            .WithDescription("Reads every open Shopify order with every line and fulfillment order. The snapshot is replaced only when the whole read succeeds; otherwise the last snapshot stays and the failure is recorded. Read-only toward Shopify. Needs read_orders, and read_merchant_managed_fulfillment_orders for locations, deadlines and holds. Owner only. Send the antiforgery token in the X-CSRF-TOKEN header.");

        group.MapPut("/{id:guid}/ship-by", async (Guid id, SetShopifyOrderShipByContract body, HttpContext context, IAntiforgery antiforgery, ShopifyOrderService service) =>
            await EditAsync(context, antiforgery, (eTag, actor) => service.SetPlanningShipByAsync(id, eTag, body?.ShipBy, actor, context.RequestAborted)).ConfigureAwait(false))
            .WithSummary("Set a Shopify order's planning ship-by date")
            .WithDescription("Stores the owner's ship-by date for planning an order Shopify gives no deadline for; a null date clears it. Not sent to Shopify. Owner only. Requires If-Match and the antiforgery token.");

        group.MapPut("/lines/{id:guid}/variant", async (Guid id, SetShopifyOrderLineVariantContract body, HttpContext context, IAntiforgery antiforgery, ShopifyOrderService service) =>
            await EditAsync(context, antiforgery, (eTag, actor) => service.SetLineVariantAsync(id, eTag, body?.VariantId, actor, context.RequestAborted)).ConfigureAwait(false))
            .WithSummary("Match a Shopify order line to a product")
            .WithDescription("Stores the owner's product for a line; a null product goes back to the Shopify variant link. The match survives refreshes. Owner only. Requires If-Match and the antiforgery token.");

        group.MapPut("/{id:guid}/duplicate-decision", async (Guid id, SetShopifyDuplicateDecisionContract body, HttpContext context, IAntiforgery antiforgery, ShopifyOrderService service) =>
            await EditAsync(context, antiforgery, (eTag, actor) => Enum.TryParse(body?.Decision, true, out ShopifyDuplicateDecision decision) && Enum.IsDefined(decision)
                ? service.SetDuplicateDecisionAsync(id, eTag, decision, actor, context.RequestAborted)
                : Task.FromResult(Result.Failure(ErrorCode.Validation, "The decision must be None or Separate."))).ConfigureAwait(false))
            .WithSummary("Decide whether a suspected Faire duplicate is separate")
            .WithDescription("Separate plans the order as Shopify demand; None holds it for review again. To treat it as the Faire order, link the Faire order to it instead. Owner only. Requires If-Match and the antiforgery token.");
        return routes;
    }

    private static async Task<IResult> EditAsync(HttpContext context, IAntiforgery antiforgery, Func<string, ActorContext, Task<Result>> edit)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!MutationHeaders.TryGetIfMatch(context, out string? eTag) || eTag is null)
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The 'If-Match' header is required to change a Shopify order."), context);
        }

        Result result = await edit(eTag, ActorContextResolver.Resolve(context.User)).ConfigureAwait(false);
        return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
    }

    private static ShopifyOrdersResponse ToResponse(ShopifyPlanningView view) => new(
        view.IsConnected,
        view.ConnectionProblem,
        view.LastSuccessAtUtc,
        view.LastAttemptAtUtc,
        view.LastError,
        view.LastNote,
        [.. view.Orders.Select(order => new ShopifyOrderResponse(
            order.Id,
            order.ShopifyOrderId,
            order.Name,
            order.OrderedAtUtc,
            order.ShopifyShipBy,
            order.PlanningShipBy,
            order.FinancialStatus,
            order.FulfillmentStatus,
            order.Location.ToString(),
            order.HoldReason,
            order.IsPaymentPending,
            order.LinkedFaireOrderId,
            order.LinkedFaireOrderNumber,
            order.SuspectedDuplicate,
            order.SuspectedFaireOrderNumber,
            order.DuplicateDecision.ToString(),
            order.Closure.ToString(),
            order.IsPlanned,
            order.ETag,
            [.. order.Lines.Select(line => new ShopifyOrderLineResponse(
                line.Id, line.Title, line.VariantTitle, line.Sku, line.VariantId, line.IsManualMatch, line.VariantLabel, line.MatchedSku,
                line.CurrentQuantity, line.RemainingAtWorkshop, line.RemainingElsewhere, line.ETag))],
            order.ProductionNotes,
            order.CustomerName))],
        [.. view.Reservations.Select(item => new ShopifyReservationResponse(item.Channel, item.OrderId, item.VariantId, item.Units))],
        [.. view.Variants.Select(item => new ShopifyVariantReservationResponse(item.VariantId, item.OnHand, item.Committed, item.Available, item.Supported, item.Demand, item.Notes))],
        view.AdminOrdersUrl);
}
