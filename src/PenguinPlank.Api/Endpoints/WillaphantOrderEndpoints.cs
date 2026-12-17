using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>Owner-only Willaphant email order endpoints for manual paste workflow.</summary>
public static class WillaphantOrderEndpoints
{
    public static IEndpointRouteBuilder MapWillaphantOrderEndpoints(this IEndpointRouteBuilder routes)
    {
        RouteGroupBuilder group = routes.MapGroup("/api/v1/willaphant-orders").RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapPost("/parse", ParseEmailAsync)
            .WithSummary("Parse a pasted Willaphant email and return extracted order with match status");

        group.MapPost("/import", ImportOrderAsync)
            .WithSummary("Import a parsed Willaphant order with resolved SKU mappings");

        group.MapPost("/sync", RefreshAsync)
            .WithSummary("Trigger Willaphant mailbox sync and import new orders");

        group.MapGet("/sync-status", GetSyncStatusAsync)
            .WithSummary("Get current Willaphant mailbox synchronization status");

        group.MapGet("/review-queue", GetReviewQueueAsync)
            .WithSummary("Get orders and unparseable emails awaiting manual review");

        group.MapPost("/confirm-review", ConfirmReviewItemAsync)
            .WithSummary("Confirm and import a review queue item with resolved SKU mappings");

        group.MapDelete("/review-queue/{reviewItemId:guid}", DiscardReviewItemAsync)
            .WithSummary("Discard a review item without importing the order");

        group.MapPost("/retry-unparseable/{unparseableId:guid}", RetryUnparseableAsync)
            .WithSummary("Retry parsing an unparseable email by refetching from mailbox");

        return routes;
    }

    private static async Task<IResult> ParseEmailAsync(
        WillaphantEmailParseRequest body,
        HttpContext context,
        IAntiforgery antiforgery,
        IWillaphantEmailParser parser,
        ICatalogSkuMatcher matcher)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (string.IsNullOrWhiteSpace(body.EmailBody))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "Email body is required."), context);
        }

        // Parse the email
        Result<ParsedWillaphantOrder> parseResult = await parser.ParseEmailAsync(body.EmailBody, context.RequestAborted).ConfigureAwait(false);
        if (parseResult.IsFailure)
        {
            return CatalogResults.Problem(parseResult.Error, context);
        }

        ParsedWillaphantOrder order = parseResult.Value;

        // Match SKUs to catalog
        MatchResult matchResult = await matcher.MatchLinesToCatalogAsync(order.LineItems, context.RequestAborted).ConfigureAwait(false);

        // Build response with match status for each line
        var response = new WillaphantOrderPreviewResponse(
            order.OrderNumber,
            order.OrderDate,
            order.ShipDate,
            order.RetailerName,
            order.LineItems.Select(line =>
            {
                bool isMatched = matchResult.MatchedLines.ContainsKey(line.Position);
                string? matchStatus = isMatched ? "Matched" :
                    matchResult.UnmatchedReasons.TryGetValue(line.Position, out string? reason) ? reason : null;

                return new WillaphantLinePreviewResponse(
                    line.Position,
                    line.Sku,
                    line.Description,
                    line.Quantity,
                    line.UnitPrice,
                    isMatched ? matchResult.MatchedLines[line.Position] : null,
                    matchStatus);
            }).ToList());

        return Results.Ok(response);
    }

    private static async Task<IResult> ImportOrderAsync(
        WillaphantOrderImportRequest body,
        HttpContext context,
        IAntiforgery antiforgery,
        IOrderImporter importer)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (body.Order is null)
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "Order data is required."), context);
        }

        if (body.LineVariantIds is null || body.LineVariantIds.Count == 0)
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "Line variant mappings are required."), context);
        }

        // Reconstruct ParsedWillaphantOrder from request
        var parsedOrder = new ParsedWillaphantOrder(
            body.Order.OrderNumber,
            body.Order.OrderDate,
            body.Order.ShipDate,
            body.Order.RetailerName,
            body.Order.Lines.Select(line => new ParsedWillaphantLineItem(
                line.Position,
                line.Sku,
                line.Description,
                line.Quantity,
                line.UnitPrice)).ToList());

        // Build MatchResult from provided variant IDs
        var matchResult = new MatchResult(
            body.LineVariantIds.ToDictionary(kvp => kvp.Key, kvp => kvp.Value),
            new Dictionary<int, string>());

        // Validate all lines are matched
        if (parsedOrder.LineItems.Any(line => !matchResult.MatchedLines.ContainsKey(line.Position)))
        {
            return CatalogResults.Problem(
                new BusinessError(ErrorCode.Validation, "All lines must have variant IDs assigned."),
                context);
        }

        // Import the order
        Result<ImportOrderResult> result = await importer.ImportOrderAsync(
            parsedOrder,
            matchResult,
            context.RequestAborted).ConfigureAwait(false);

        if (result.IsFailure)
        {
            return CatalogResults.Problem(result.Error, context);
        }

        return Results.Ok(new WillaphantOrderImportResponse(
            result.Value.OrderId,
            result.Value.WasNewOrder,
            result.Value.LineCount));
    }

        private static async Task<IResult> RefreshAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        IWillaphantOrderSync sync)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        Result<WillaphantOrderRefreshResult> result = await sync.RefreshAsync(context.RequestAborted).ConfigureAwait(false);

        if (result.IsFailure)
        {
            return CatalogResults.Problem(result.Error, context);
        }

        var response = new WillaphantOrderRefreshResponse(
            "Completed",
            result.Value.NewOrders + result.Value.SkippedOrders + result.Value.ReviewQueued,
            result.Value.NewOrders,
            result.Value.UnparseableEmails);

        return Results.Ok(response);
    }
    private static async Task<IResult> GetSyncStatusAsync(
        HttpContext context,
        IWillaphantOrderSync sync)
    {
        WillaphantOrderSyncStatus status = await sync.GetSyncStatusAsync(context.RequestAborted).ConfigureAwait(false);

        return Results.Ok(new
        {
            LastSuccessfulSyncUtc = status.LastSuccessfulSyncUtc,
            LastAttemptUtc = status.LastAttemptUtc,
            LastErrorMessage = status.LastErrorMessage,
            ReviewQueueCount = status.ReviewQueueCount,
            UnparseableCount = status.UnparseableCount
        });
    }

    private static async Task<IResult> GetReviewQueueAsync(
        HttpContext context,
        IWillaphantOrderSync sync)
    {
        WillaphantReviewQueueResult result = await sync.GetReviewQueueAsync(context.RequestAborted).ConfigureAwait(false);

        var response = new WillaphantReviewQueueResponse(
            result.ReviewItems.Select(item => new WillaphantReviewItemResponse(
                item.Id,
                item.OrderNumber,
                item.OrderDate,
                item.ShipDate,
                item.RetailerName,
                item.LineItems.Select(line => new WillaphantReviewLineItemResponse(
                    line.Position,
                    line.Sku,
                    line.Description,
                    line.Quantity,
                    line.UnitPrice,
                    line.MatchedVariantId,
                    line.MatchStatus)).ToList(),
                item.FailureReason,
                item.ReceivedAtUtc)).ToList(),
            result.UnparseableItems.Select(item => new UnparseableEmailResponse(
                item.Id,
                item.MailboxUidValidity,
                item.MessageUid,
                item.SubjectLine,
                item.FailureReason,
                item.ReceivedAtUtc)).ToList());

        return Results.Ok(response);
    }

    private static async Task<IResult> ConfirmReviewItemAsync(
        WillaphantConfirmReviewRequest body,
        HttpContext context,
        IAntiforgery antiforgery,
        IWillaphantOrderSync sync)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (body.ReviewItemId == Guid.Empty)
        {
            return CatalogResults.Problem(
                new BusinessError(ErrorCode.Validation, "Review item ID is required."),
                context);
        }

        if (body.LineVariantMappings is null || body.LineVariantMappings.Count == 0)
        {
            return CatalogResults.Problem(
                new BusinessError(ErrorCode.Validation, "Line variant mappings are required."),
                context);
        }

        Result<Guid> result = await sync.ConfirmReviewItemAsync(
            body.ReviewItemId,
            body.LineVariantMappings,
            context.RequestAborted).ConfigureAwait(false);

        if (result.IsFailure)
        {
            return CatalogResults.Problem(result.Error, context);
        }

        return Results.Ok(new WillaphantOrderImportResponse(
            result.Value,
            true,
            body.LineVariantMappings.Count));
    }

    private static async Task<IResult> DiscardReviewItemAsync(
        Guid reviewItemId,
        HttpContext context,
        IAntiforgery antiforgery,
        IWillaphantOrderSync sync)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (reviewItemId == Guid.Empty)
        {
            return CatalogResults.Problem(
                new BusinessError(ErrorCode.Validation, "Review item ID is required."),
                context);
        }

        Result result = await sync.DiscardReviewItemAsync(
            reviewItemId,
            context.RequestAborted).ConfigureAwait(false);

        if (result.IsFailure)
        {
            return CatalogResults.Problem(result.Error, context);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> RetryUnparseableAsync(
        Guid unparseableId,
        HttpContext context,
        IAntiforgery antiforgery,
        IWillaphantOrderSync sync)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (unparseableId == Guid.Empty)
        {
            return CatalogResults.Problem(
                new BusinessError(ErrorCode.Validation, "Unparseable email ID is required."),
                context);
        }

        Result result = await sync.RetryUnparseableAsync(
            unparseableId,
            context.RequestAborted).ConfigureAwait(false);

        if (result.IsFailure)
        {
            return CatalogResults.Problem(result.Error, context);
        }

        return Results.Ok(new { Success = true, Message = result.Message ?? "Retry completed successfully." });
    }
}