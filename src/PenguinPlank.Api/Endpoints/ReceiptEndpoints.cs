using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Expenses;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>Owner-only receipt upload and download, independent of the shared media library.</summary>
public static class ReceiptEndpoints
{
    public static IEndpointRouteBuilder MapReceiptEndpoints(this IEndpointRouteBuilder routes)
    {
        RouteGroupBuilder group = routes.MapGroup("/api/v1/expenses/{expenseId:guid}/receipts")
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapGet("/", async (Guid expenseId, HttpContext context, ReceiptService service) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            Result<IReadOnlyList<ReceiptRecord>> result = await service.ListAsync(
                expenseId, ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.Ok(result.Value);
        });

        group.MapGet("/{receiptId:guid}", async (Guid expenseId, Guid receiptId, HttpContext context, ReceiptService service) =>
        {
            Result<ReceiptContent> result = await service.GetAsync(
                expenseId, receiptId, ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, context);
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            string extension = result.Value.ContentType switch
            {
                "application/pdf" => "pdf",
                "image/jpeg" => "jpg",
                "image/png" => "png",
                "image/gif" => "gif",
                "image/webp" => "webp",
                _ => throw new InvalidOperationException("Stored receipt has an unsupported content type."),
            };
            return Results.File(result.Value.Content, result.Value.ContentType, $"receipt-{receiptId:D}.{extension}");
        });

        group.MapPut("/{receiptId:guid}", async (
            Guid expenseId, Guid receiptId, HttpContext context, IAntiforgery antiforgery, ReceiptService service) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            if (context.Request.ContentLength > ReceiptService.MaxBytes)
            {
                return Rejected(context);
            }

            using var buffer = new MemoryStream();
            byte[] chunk = new byte[81920];
            int count;
            while ((count = await context.Request.Body.ReadAsync(chunk, context.RequestAborted).ConfigureAwait(false)) != 0)
            {
                if (buffer.Length + count > ReceiptService.MaxBytes)
                {
                    return Rejected(context);
                }

                await buffer.WriteAsync(chunk.AsMemory(0, count), context.RequestAborted).ConfigureAwait(false);
            }

            string contentType = context.Request.ContentType ?? "";
            Result result = await service.SaveAsync(expenseId, receiptId, contentType,
                buffer.ToArray(), ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.Ok(new ReceiptRecord(receiptId, contentType));
        }).RequireRateLimiting(PenguinPlank.Api.Composition.RateLimitingOptions.CostlyPolicyName);

        return routes;
    }

    private static IResult Rejected(HttpContext context) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.UploadRejected, "The receipt must be no larger than 5 MB."), context);
}
