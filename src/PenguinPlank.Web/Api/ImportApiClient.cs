using PenguinPlank.Contracts.CatalogImport;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.ShopifySync;

namespace PenguinPlank.Web.Api;

/// <summary>Default <see cref="IImportApiClient"/> over <see cref="ApiRequestSender"/>.</summary>
public sealed class ImportApiClient : IImportApiClient
{
    private const string Root = "api/v1/catalog-imports";
    private const string Previews = Root + "/previews";
    private const string CsvContentType = "text/csv";
    private const string ShopifySyncRoot = "api/v1/shopify-sync/connections";

    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    /// <param name="sender">The request sender.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sender"/> is <see langword="null"/>.</exception>
    public ImportApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<ImportPreviewResponse>> CreatePreviewAsync(byte[] csvBytes, ImportPreviewUploadOptions options, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(csvBytes);
        ArgumentNullException.ThrowIfNull(options);
        return _sender.SendBytesAsync<ImportPreviewResponse>(
            HttpMethod.Post, $"{Previews}{options.ToQueryString()}", csvBytes, CsvContentType, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<ImportPreviewResponse>> GetPreviewAsync(Guid previewId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<ImportPreviewResponse>($"{Previews}/{previewId:D}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<PagedResponse<ImportPreviewRowResponse>>> ListRowsAsync(Guid previewId, ImportRowsQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _sender.GetAsync<PagedResponse<ImportPreviewRowResponse>>($"{Previews}/{previewId:D}/rows{query.ToQueryString()}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<ImportPreviewResponse>> UpdateDecisionsAsync(Guid previewId, ImportDecisionsContract decisions, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return _sender.SendAsync<ImportDecisionsContract, ImportPreviewResponse>(
            HttpMethod.Put, $"{Previews}/{previewId:D}/decisions", decisions, eTag, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<string>> GetReportAsync(Guid previewId, CancellationToken cancellationToken = default) =>
        _sender.GetTextAsync($"{Previews}/{previewId:D}/report", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<ImportRunResponse>> ApplyAsync(Guid previewId, ApplyImportContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<ApplyImportContract, ImportRunResponse>(
            HttpMethod.Post, $"{Previews}/{previewId:D}/apply", request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<ImportRunResponse>> GetRunAsync(Guid runId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<ImportRunResponse>($"{Root}/runs/{runId:D}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<ShopifySyncResponse>> SyncShopifyAsync(Guid connectionId, ShopifySyncContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<ShopifySyncContract, ShopifySyncResponse>(
            HttpMethod.Post, $"{ShopifySyncRoot}/{connectionId:D}", request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<ShopifySyncStatusResponse>> GetShopifySyncStatusAsync(Guid connectionId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<ShopifySyncStatusResponse>($"{ShopifySyncRoot}/{connectionId:D}", cancellationToken);
}
