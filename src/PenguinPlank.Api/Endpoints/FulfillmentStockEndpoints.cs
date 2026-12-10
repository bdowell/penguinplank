using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Domain.Common;
namespace PenguinPlank.Api.Endpoints;

/// <summary>Read-only Shopify stock counts (signed-in staff and the owner) and the owner-only workshop location mapping. Reading stock never reserves or deducts it.</summary>
public static class FulfillmentStockEndpoints
{
    /// <summary>The most variants one request may ask about.</summary>
    public const int MaximumVariants = 200;

    /// <summary>
    /// The most orders one commitment request may ask about; each linked order is one Shopify read. Shopify's committed units
    /// are shared across the orders of one request, so a plan asks for all of its linked orders at once.
    /// </summary>
    public const int MaximumCommitmentOrders = 100;

    /// <summary>Maps the fulfillment stock endpoint.</summary>
    /// <param name="routes">The route builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IEndpointRouteBuilder MapFulfillmentStockEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        RouteGroupBuilder group = routes.MapGroup("/api/v1/fulfillment")
            .WithTags("Fulfillment");
        group.MapGet("/stock", GetStockAsync)
            .RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner)
            .WithSummary("Read synced finished-goods quantities")
            .WithDescription("Returns the available quantity Shopify reported at the last sync for the workshop's Shopify location. A variant whose stock cannot be verified has no quantity and names the reason; units at other Shopify locations are reported but not counted. Signed-in staff and owner. Read-only.");

        group.MapGet("/shopify-commitments", GetShopifyCommitmentsAsync)
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .WithSummary("Read the stock Shopify committed to linked Faire orders")
            .WithDescription("For each requested Faire order linked to a Shopify order, reads that order from Shopify and returns its unfulfilled units per catalog variant, or why they cannot be counted. Needs the read_orders permission on the Shopify app. Owner only. Read-only.");

        group.MapGet("/workshop-location", async (HttpContext context, WorkshopShopifyLocationService service) =>
        {
            Result<IReadOnlyList<ShopifyLocationChoice>> result = await service.ListAsync(
                ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.Ok(result.Value.Select(item =>
                new ShopifyLocationChoiceResponse(item.ConnectionId, item.ShopifyLocationId, item.Name, item.IsWorkshop, item.UnitsReported)));
        })
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .WithSummary("List the Shopify locations that can be the workshop")
            .WithDescription("Lists the Shopify locations the sync has seen, marks the one that is the workshop, and gives the units Shopify reported at each. Owner only.");

        group.MapPut("/workshop-location", async (
            SetWorkshopShopifyLocationContract body, HttpContext context, IAntiforgery antiforgery, WorkshopShopifyLocationService service) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            if (body is null)
            {
                return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "Choose a Shopify location."), context);
            }

            Result result = await service.SetAsync(body.ConnectionId, body.ShopifyLocationId, ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        })
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .WithSummary("Make a Shopify location the workshop")
            .WithDescription("Maps the Shopify location to the workshop, so the sync writes its stock there. Every other Shopify location the sync created is emptied through ledger corrections and deactivated, and is ignored for stock from then on. Safe to repeat. Owner only. Send the antiforgery token in the X-CSRF-TOKEN header.");
        return routes;
    }

    private static async Task<IResult> GetShopifyCommitmentsAsync(HttpContext context, ReadShopifyCommitmentsUseCase useCase, Guid[]? faireOrderIds)
    {
        Guid[] ids = faireOrderIds ?? [];
        if (ids.Length > MaximumCommitmentOrders)
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, $"Ask for at most {MaximumCommitmentOrders} orders at a time."), context);
        }

        IReadOnlyList<OrderCommitment> commitments = await useCase.ExecuteAsync(ids, context.RequestAborted).ConfigureAwait(false);
        return Results.Ok(new ShopifyCommitmentsResponse(
            [.. commitments.Select(commitment => new ShopifyOrderCommitmentResponse(
                commitment.FaireOrderId,
                commitment.IsVerified,
                commitment.IsVerified ? null : commitment.Reason.ToString(),
                commitment.Detail,
                [.. commitment.Units.OrderBy(unit => unit.Key).Select(unit => new ShopifyCommittedUnitsResponse(unit.Key, unit.Value, commitment.CountedFrom?.GetValueOrDefault(unit.Key)))]))]));
    }

    private static async Task<IResult> GetStockAsync(HttpContext context, IFulfillmentStockReader reader, Guid[]? variantIds)
    {
        Guid[] ids = variantIds ?? [];
        if (ids.Length > MaximumVariants)
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, $"Ask for at most {MaximumVariants} variants at a time."), context);
        }

        FulfillmentStockSnapshot snapshot = await reader.ReadAsync(ids, context.RequestAborted).ConfigureAwait(false);
        return Results.Ok(new FulfillmentStockResponse(
            [.. snapshot.Locations.Select(location => new FulfillmentLocationResponse(location.LocationId, location.Name, location.IsShopifyLocation))],
            [.. snapshot.Items.Select(item => new FulfillmentStockItemResponse(
                item.VariantId,
                item.AvailableQuantity,
                item.UnknownReason == StockUnknownReason.None ? null : item.UnknownReason.ToString(),
                item.SyncedAtUtc,
                item.UnitsAtOtherShopifyLocations))]));
    }
}
