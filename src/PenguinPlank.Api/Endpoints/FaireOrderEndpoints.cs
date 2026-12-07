using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Api.Composition;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>Owner-only catalog and mapping endpoints for Faire packing slips.</summary>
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
                    line.UnitPrice, line.VariantId, line.VariantLabel, line.ETag, line.ProductDescription))])));
        });
        group.MapPost("/", ImportAsync).RequireRateLimiting(RateLimitingOptions.CostlyPolicyName);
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

            Result result = await catalog.MapLineAsync(lineId, body.VariantId, eTag!, context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        });
        return routes;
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

        Result<Guid> result = await importer.ExecuteAsync(buffer.ToArray(), key, ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
        return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.Ok(new FaireImportResponse(result.Value));
    }
}
