using PenguinPlank.Contracts.CatalogImport;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.ShopifySync;

namespace PenguinPlank.Web.Api;

/// <summary>
/// Typed client for the Owner-only <c>/api/v1/catalog-imports</c> endpoints: preview upload and reads,
/// decisions, the error report, apply, and run lookup.
/// </summary>
/// <remarks>
/// Mutating methods take an optional <c>idempotencyKey</c>; pass the same key when resubmitting after
/// a <see cref="ApiErrorKind.Connectivity"/> failure. The preview's <c>ETag</c> is read from
/// <see cref="ImportPreviewResponse.ETag"/> and echoed as <c>If-Match</c> on a decision update. A stale
/// or rejected apply surfaces the affected rows in <see cref="ApiError.Rows"/> and
/// <see cref="ApiError.RowCount"/>. The list of Shopify connections comes from the integrations
/// endpoints, not from this client.
/// </remarks>
public interface IImportApiClient
{
    /// <summary>Uploads a Shopify CSV and creates a preview.</summary>
    /// <param name="csvBytes">The raw CSV bytes.</param>
    /// <param name="options">The connection and import options.</param>
    /// <param name="idempotencyKey">The key to send; a new one is generated when <see langword="null"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview summary.</returns>
    Task<ApiResult<ImportPreviewResponse>> CreatePreviewAsync(byte[] csvBytes, ImportPreviewUploadOptions options, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Gets a stored preview.</summary>
    /// <param name="previewId">The preview id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview summary.</returns>
    Task<ApiResult<ImportPreviewResponse>> GetPreviewAsync(Guid previewId, CancellationToken cancellationToken = default);

    /// <summary>Lists the planned rows of a preview.</summary>
    /// <param name="previewId">The preview id.</param>
    /// <param name="query">The filters and paging.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page of rows.</returns>
    Task<ApiResult<PagedResponse<ImportPreviewRowResponse>>> ListRowsAsync(Guid previewId, ImportRowsQuery query, CancellationToken cancellationToken = default);

    /// <summary>Replaces the decisions of a preview and recomputes the plan.</summary>
    /// <param name="previewId">The preview id.</param>
    /// <param name="decisions">The complete set of decisions.</param>
    /// <param name="eTag">The <c>ETag</c> of the preview last read.</param>
    /// <param name="idempotencyKey">The key to send; a new one is generated when <see langword="null"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The updated preview summary with its new <c>ETag</c>.</returns>
    Task<ApiResult<ImportPreviewResponse>> UpdateDecisionsAsync(Guid previewId, ImportDecisionsContract decisions, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Downloads the error report of a preview as CSV text.</summary>
    /// <param name="previewId">The preview id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report text.</returns>
    Task<ApiResult<string>> GetReportAsync(Guid previewId, CancellationToken cancellationToken = default);

    /// <summary>Applies the selected rows of a preview to the catalog.</summary>
    /// <param name="previewId">The preview id.</param>
    /// <param name="request">The expected create and update row counts.</param>
    /// <param name="idempotencyKey">The key to send; a new one is generated when <see langword="null"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The import run.</returns>
    Task<ApiResult<ImportRunResponse>> ApplyAsync(Guid previewId, ApplyImportContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Gets a recorded import run.</summary>
    /// <param name="runId">The run id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The import run.</returns>
    Task<ApiResult<ImportRunResponse>> GetRunAsync(Guid runId, CancellationToken cancellationToken = default);

    /// <summary>Runs a manual, read-only Shopify sync for a connection.</summary>
    /// <param name="connectionId">The Shopify connection.</param>
    /// <param name="request">The sync options.</param>
    /// <param name="idempotencyKey">The key to send; a new one is generated when <see langword="null"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The sync summary, including the preview to review.</returns>
    Task<ApiResult<ShopifySyncResponse>> SyncShopifyAsync(Guid connectionId, ShopifySyncContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Gets when a connection last finished a Shopify sync without failures.</summary>
    /// <param name="connectionId">The Shopify connection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The sync status.</returns>
    Task<ApiResult<ShopifySyncStatusResponse>> GetShopifySyncStatusAsync(Guid connectionId, CancellationToken cancellationToken = default);
}
