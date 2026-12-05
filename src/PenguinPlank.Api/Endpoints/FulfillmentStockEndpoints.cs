using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Domain.Common;
namespace PenguinPlank.Api.Endpoints;

/// <summary>Owner-only, read-only fulfillment stock for order planning. It does not reserve or deduct stock.</summary>
public static class FulfillmentStockEndpoints
{
    /// <summary>The most variants one request may ask about.</summary>
    public const int MaximumVariants = 200;

    /// <summary>Maps the fulfillment stock endpoint.</summary>
    /// <param name="routes">The route builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IEndpointRouteBuilder MapFulfillmentStockEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        routes.MapGroup("/api/v1/fulfillment")
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .WithTags("Fulfillment")
            .MapGet("/stock", GetStockAsync)
            .WithSummary("Read synced finished-goods quantities")
            .WithDescription("Returns the quantity the Shopify sync mirrored into fulfillment locations for each variant. A variant whose stock cannot be verified has no quantity. Owner only. Read-only.");
        return routes;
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
            [.. snapshot.Locations.Select(location => new FulfillmentLocationResponse(location.LocationId, location.Name))],
            [.. snapshot.Items.Select(item => new FulfillmentStockItemResponse(item.VariantId, item.AvailableQuantity))]));
    }
}
