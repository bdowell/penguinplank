using Microsoft.AspNetCore.Antiforgery;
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
        RouteGroupBuilder group = routes.MapGroup("/api/v1/fulfillment")
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .WithTags("Fulfillment");
        group.MapGet("/stock", GetStockAsync)
            .WithSummary("Read synced finished-goods quantities")
            .WithDescription("Returns the available quantity Shopify reported at the last sync, at the locations selected for fulfillment in Settings. A variant whose stock cannot be verified has no quantity and names the reason. Owner only. Read-only.");

        group.MapGet("/locations", async (HttpContext context, FulfillmentLocationSettingsService service) =>
        {
            Result<IReadOnlyList<FulfillmentLocationSetting>> result = await service.ListAsync(
                ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.Ok(result.Value.Select(item =>
                new FulfillmentLocationSettingResponse(item.Id, item.Name, item.Code, item.Type, item.Enabled, item.ETag)));
        });

        group.MapPut("/locations/{id:guid}", async (
            Guid id, SetFulfillmentLocationContract body, HttpContext context, IAntiforgery antiforgery, FulfillmentLocationSettingsService service) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            if (body?.Enabled is null || !MutationHeaders.TryGetIfMatch(context, out string? version))
            {
                return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The selection and If-Match header are required."), context);
            }

            Result result = await service.SetAsync(id, body.Enabled.Value, version, ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        });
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
            [.. snapshot.Locations.Select(location => new FulfillmentLocationResponse(location.LocationId, location.Name, location.IsShopifyLocation))],
            [.. snapshot.Items.Select(item => new FulfillmentStockItemResponse(
                item.VariantId,
                item.AvailableQuantity,
                item.UnknownReason == StockUnknownReason.None ? null : item.UnknownReason.ToString(),
                item.SyncedAtUtc))]));
    }
}
