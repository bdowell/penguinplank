using PenguinPlank.Contracts.CatalogImport;
using PenguinPlank.Contracts.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// OpenAPI metadata for the catalog CSV import endpoints (requirement 18.3): the summary, the request
/// and response shapes, the Owner-only permission, the stable error codes, and examples.
/// </summary>
/// <remarks>
/// The metadata uses the minimal-API conventions (<c>WithSummary</c>, <c>WithDescription</c>,
/// <c>Accepts</c>, <c>Produces</c>, <c>ProducesProblem</c>) that <c>AddOpenApi</c> reads. Request headers
/// are read directly from the <see cref="HttpContext"/> by the handlers and are not model-bound, so the
/// descriptions state them. Every error body is an RFC 7807 problem whose <c>code</c> extension carries the
/// stable error code named in the description. This type holds metadata only and no behavior.
/// </remarks>
internal static class CatalogImportEndpointDescriptions
{
    private const string AccessNote =
        "Owner only: an anonymous caller receives 401 and a Staff caller receives 403.";
    private const string MutationNote =
        " Send the antiforgery token from GET /api/v1/auth/csrf in the X-CSRF-TOKEN header; a missing or "
        + "invalid token is rejected (403).";

    /// <summary>Tags the group and adds the 401 and 403 responses shared by every endpoint.</summary>
    /// <param name="group">The catalog import route group.</param>
    /// <returns>The same group, for chaining.</returns>
    internal static RouteGroupBuilder DescribeGroup(this RouteGroupBuilder group)
    {
        return group
            .WithTags("Catalog import")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    /// <summary>Describes <c>POST /previews</c>.</summary>
    /// <param name="builder">The endpoint builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    internal static RouteHandlerBuilder DescribeCreatePreview(this RouteHandlerBuilder builder)
    {
        return builder
            .WithName("CreateCatalogImportPreview")
            .WithSummary("Upload a Shopify CSV and create an import preview.")
            .WithDescription(
                AccessNote + MutationNote + " Nothing is written to the catalog; the preview is stored "
                + "for review. "
                + "Request: the raw CSV file is the body (not multipart), with Content-Type text/csv, "
                + "application/csv, or application/vnd.ms-excel (otherwise 413 UploadRejected). Query: "
                + "connectionId (required GUID of the Shopify connection), unitOfMeasure (optional), "
                + "includeArchived (default false), fileName (optional label for the report). Headers: "
                + "Idempotency-Key (required); a retry with the same key and file returns the same preview. "
                + "Response: 201 ImportPreviewResponse with an ETag header (the preview version, to send "
                + "as If-Match when changing decisions) and a Location header for GET /previews/{id}. "
                + "Errors (problem+json 'code'): 400 ImportFileRejected (unreadable or malformed CSV), "
                + "400 Validation (missing connectionId or Idempotency-Key, or an unknown or non-Shopify connection), 413 UploadRejected (file "
                + "over the size limit or unsupported content type), 409 IdempotencyConflict (key reused "
                + "with a different file). "
                + "Example: POST /api/v1/catalog-imports/previews?connectionId=3fa85f64-5717-4562-b3fc-2c963f66afa6"
                + "&includeArchived=false with 'Content-Type: text/csv' and 'Idempotency-Key: import-2025-01'.")
            .Accepts<string>("text/csv", "application/csv", "application/vnd.ms-excel")
            .Produces<ImportPreviewResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }

    /// <summary>Describes <c>GET /previews/{id}</c>.</summary>
    /// <param name="builder">The endpoint builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    internal static RouteHandlerBuilder DescribeGetPreview(this RouteHandlerBuilder builder)
    {
        return builder
            .WithName("GetCatalogImportPreview")
            .WithSummary("Get an import preview summary.")
            .WithDescription(
                AccessNote + " Returns the preview counts, decisions, and version. Response: 200 "
                + "ImportPreviewResponse with an ETag header. Errors: 404 ImportPreviewNotFound (the "
                + "preview is unknown, expired, or already applied). "
                + "Example: GET /api/v1/catalog-imports/previews/3fa85f64-5717-4562-b3fc-2c963f66afa6.")
            .Produces<ImportPreviewResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    /// <summary>Describes <c>GET /previews/{id}/rows</c>.</summary>
    /// <param name="builder">The endpoint builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    internal static RouteHandlerBuilder DescribeListPreviewRows(this RouteHandlerBuilder builder)
    {
        return builder
            .WithName("ListCatalogImportPreviewRows")
            .WithSummary("List the rows of an import preview.")
            .WithDescription(
                AccessNote + " Rows are returned in file order. Query: outcome (Create, Update, "
                + "Unchanged, Skipped, or Error), severity (message severity filter), page (default 1), "
                + "pageSize (default 50, maximum 200). Response: 200 PagedResponse of "
                + "ImportPreviewRowResponse. Errors: 400 Validation (an unrecognized outcome or severity), "
                + "404 ImportPreviewNotFound. "
                + "Example: GET /api/v1/catalog-imports/previews/3fa85f64-5717-4562-b3fc-2c963f66afa6/rows"
                + "?outcome=Update&page=1&pageSize=50.")
            .Produces<PagedResponse<ImportPreviewRowResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    /// <summary>Describes <c>PUT /previews/{id}/decisions</c>.</summary>
    /// <param name="builder">The endpoint builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    internal static RouteHandlerBuilder DescribeUpdateDecisions(this RouteHandlerBuilder builder)
    {
        return builder
            .WithName("UpdateCatalogImportDecisions")
            .WithSummary("Replace the row selections, SKU choices, and type-tracking decisions of a preview.")
            .WithDescription(
                AccessNote + MutationNote + " Request: an ImportDecisionsContract body. Headers: "
                + "If-Match (required, the ETag last received for the preview) and Idempotency-Key "
                + "(required). Response: 200 ImportPreviewResponse with the new ETag header. Errors: "
                + "400 Validation (missing header or invalid decisions), 404 ImportPreviewNotFound, "
                + "412 StaleVersion (the preview changed; fetch it again and retry), 409 "
                + "IdempotencyConflict (key reused with a different body). "
                + "Example: PUT /api/v1/catalog-imports/previews/3fa85f64-5717-4562-b3fc-2c963f66afa6/decisions "
                + "with 'If-Match: \"AAAAAAAAB9E=\"' and 'Idempotency-Key: decisions-1'.")
            .Accepts<ImportDecisionsContract>("application/json")
            .Produces<ImportPreviewResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
    }

    /// <summary>Describes <c>GET /previews/{id}/report</c>.</summary>
    /// <param name="builder">The endpoint builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    internal static RouteHandlerBuilder DescribeGetReport(this RouteHandlerBuilder builder)
    {
        return builder
            .WithName("GetCatalogImportReport")
            .WithSummary("Download the import error and warning report as CSV.")
            .WithDescription(
                AccessNote + " Response: 200 text/csv (UTF-8) sent as the attachment "
                + "catalog-import-report.csv. Errors: 404 ImportPreviewNotFound. "
                + "Example: GET /api/v1/catalog-imports/previews/3fa85f64-5717-4562-b3fc-2c963f66afa6/report.")
            .Produces<string>(StatusCodes.Status200OK, "text/csv")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    /// <summary>Describes <c>POST /previews/{id}/apply</c>.</summary>
    /// <param name="builder">The endpoint builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    internal static RouteHandlerBuilder DescribeApply(this RouteHandlerBuilder builder)
    {
        return builder
            .WithName("ApplyCatalogImportPreview")
            .WithSummary("Apply the selected rows of a preview to the catalog.")
            .WithDescription(
                AccessNote + MutationNote + " Request: an ApplyImportContract body with "
                + "expectedCreateRows and expectedUpdateRows, the counts the Owner reviewed; they must "
                + "equal the stored selection (otherwise 400 Validation). Header: Idempotency-Key (required); a retry with the same "
                + "key returns the original run. Response: 200 ImportRunResponse. Errors: 400 Validation "
                + "(missing key, count mismatch, unconfirmed type decisions, or nothing selected), "
                + "404 ImportPreviewNotFound, 409 ImportStalePreview (the catalog changed since the "
                + "preview), 409 ImportApplyRejected (the import was rolled back; the problem body "
                + "carries 'rows' and 'rowCount' extensions identifying the failing rows), "
                + "409 ImportAlreadyApplied (the preview was already applied), 409 IdempotencyConflict. "
                + "Example body: {\"expectedCreateRows\": 12, \"expectedUpdateRows\": 3}.")
            .Accepts<ApplyImportContract>("application/json")
            .Produces<ImportRunResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }

    /// <summary>Describes <c>GET /runs/{id}</c>.</summary>
    /// <param name="builder">The endpoint builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    internal static RouteHandlerBuilder DescribeGetRun(this RouteHandlerBuilder builder)
    {
        return builder
            .WithName("GetCatalogImportRun")
            .WithSummary("Get the result of an applied import run.")
            .WithDescription(
                AccessNote + " Response: 200 ImportRunResponse. Errors: 404 ImportPreviewNotFound "
                + "(no run has that identifier). "
                + "Example: GET /api/v1/catalog-imports/runs/3fa85f64-5717-4562-b3fc-2c963f66afa6.")
            .Produces<ImportRunResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }
}
