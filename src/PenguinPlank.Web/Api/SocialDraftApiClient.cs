using System.Globalization;
using System.Net.Http.Headers;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Marketing;

namespace PenguinPlank.Web.Api;

/// <summary>Same-origin client for the Owner-only social content planner routes.</summary>
public sealed class SocialDraftApiClient : ISocialDraftApiClient
{
    /// <summary>The multipart form field that carries each uploaded image.</summary>
    public const string UploadFieldName = "files";

    private const string Root = "api/v1/social-drafts";

    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    /// <param name="sender">The request sender.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sender"/> is <see langword="null"/>.</exception>
    public SocialDraftApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<PagedResponse<SocialDraftListItemResponse>>> ListAsync(string? status, PagingOptions? paging = null, CancellationToken cancellationToken = default)
    {
        var parameters = new List<KeyValuePair<string, string?>> { new("status", status) };
        if (paging is not null)
        {
            parameters.AddRange(paging.ToParameters());
        }

        return _sender.GetAsync<PagedResponse<SocialDraftListItemResponse>>(Root + QueryStringBuilder.Build(parameters), cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<SocialDraftPreviewResponse>> PreviewAsync(CreateSocialDraftContract request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string query = QueryStringBuilder.Build(
        [
            new("sourceType", request.SourceType),
            new("sourceId", QueryStringBuilder.Id(request.SourceId)),
            new("variantId", QueryStringBuilder.Id(request.VariantId)),
            new("template", request.Template),
        ]);
        return _sender.GetAsync<SocialDraftPreviewResponse>($"{Root}/preview{query}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<SocialDraftCreatedResponse>> CreateAsync(CreateSocialDraftContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<CreateSocialDraftContract, SocialDraftCreatedResponse>(HttpMethod.Post, Root, request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<SocialDraftResponse>> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<SocialDraftResponse>(DraftPath(id), cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<IReadOnlyList<SocialDraftWarningResponse>>> GetWarningsAsync(Guid id, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<IReadOnlyList<SocialDraftWarningResponse>>($"{DraftPath(id)}/warnings", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> UpdateAsync(Guid id, UpdateSocialDraftContract request, string eTag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return _sender.SendAsync(HttpMethod.Put, DraftPath(id), request, eTag, idempotencyKey: null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> RefreshAsync(Guid id, string eTag, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return _sender.SendCommandAsync(HttpMethod.Post, $"{DraftPath(id)}/refresh", eTag, idempotencyKey: null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> SetChannelStatusAsync(Guid id, string channel, SetSocialChannelStatusContract request, string eTag, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channel);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return _sender.SendAsync(
            HttpMethod.Put,
            $"{DraftPath(id)}/channels/{Uri.EscapeDataString(channel)}/status",
            request,
            eTag,
            idempotencyKey: null,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<IReadOnlyList<SocialLibraryPhotoResponse>>> ListLibraryPhotosAsync(Guid id, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<IReadOnlyList<SocialLibraryPhotoResponse>>($"{DraftPath(id)}/library-photos", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<SocialPhotoAddedResponse>> AddLibraryPhotoAsync(Guid id, Guid mediaAssetId, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        _sender.SendAsync<AddLibraryPhotoContract, SocialPhotoAddedResponse>(
            HttpMethod.Post,
            $"{DraftPath(id)}/photos/library",
            new AddLibraryPhotoContract { MediaAssetId = mediaAssetId },
            ifMatch: null,
            idempotencyKey,
            cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<SocialPhotosUploadedResponse>> UploadPhotosAsync(Guid id, IReadOnlyList<SocialPhotoUpload> files, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count == 0)
        {
            throw new ArgumentException("At least one photo is required.", nameof(files));
        }

        var form = new MultipartFormDataContent();
        foreach (SocialPhotoUpload file in files)
        {
            var part = new ByteArrayContent(file.Content);
            part.Headers.ContentType = MediaTypeHeaderValue.Parse(file.ContentType);
            form.Add(part, UploadFieldName, file.FileName);
        }

        return _sender.SendMultipartAsync<SocialPhotosUploadedResponse>(HttpMethod.Post, $"{DraftPath(id)}/photos", form, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> ReorderPhotosAsync(Guid id, IReadOnlyList<Guid> photoIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(photoIds);
        return _sender.SendAsync(
            HttpMethod.Put,
            $"{DraftPath(id)}/photos/order",
            new ReorderSocialPhotosContract { PhotoIds = photoIds },
            ifMatch: null,
            idempotencyKey: null,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> RemovePhotoAsync(Guid id, Guid photoId, CancellationToken cancellationToken = default) =>
        _sender.SendCommandAsync(HttpMethod.Delete, $"{DraftPath(id)}/photos/{photoId:D}", ifMatch: null, idempotencyKey: null, cancellationToken);

    /// <inheritdoc />
    public async Task<ApiResult<SocialPhotoDownload>> GetPhotoAsync(Guid id, Guid photoId, bool download, CancellationToken cancellationToken = default)
    {
        string path = $"{DraftPath(id)}/photos/{photoId:D}/content{(download ? "?download=true" : string.Empty)}";
        ApiResult<DownloadedFile> result = await _sender.GetBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return ToDownload(result, photoId.ToString("D", CultureInfo.InvariantCulture));
    }

    /// <inheritdoc />
    public async Task<ApiResult<SocialPhotoDownload>> GetPhotosZipAsync(Guid id, CancellationToken cancellationToken = default)
    {
        ApiResult<DownloadedFile> result = await _sender.GetBytesAsync($"{DraftPath(id)}/photos.zip", cancellationToken).ConfigureAwait(false);
        return ToDownload(result, id.ToString("D", CultureInfo.InvariantCulture));
    }

    private static string DraftPath(Guid id) => $"{Root}/{id:D}";

    private static ApiResult<SocialPhotoDownload> ToDownload(ApiResult<DownloadedFile> result, string fallbackId)
    {
        if (result.Error is not null)
        {
            return ApiResult.Failure<SocialPhotoDownload>(result.Error);
        }

        DownloadedFile file = result.Value!;
        string contentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
        string fileName = file.FileName ?? fallbackId + ExtensionFor(contentType);
        return ApiResult.Success(new SocialPhotoDownload(fileName, file.Bytes, contentType));
    }

    private static string ExtensionFor(string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        "application/zip" => ".zip",
        _ => string.Empty,
    };
}
