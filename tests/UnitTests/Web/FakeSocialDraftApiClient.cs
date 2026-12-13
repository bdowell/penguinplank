using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Marketing;
using PenguinPlank.Web.Api;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// A controllable <see cref="ISocialDraftApiClient"/> for component tests.
/// </summary>
/// <remarks>
/// Every method returns the matching <c>*Result</c> property, which starts as a success with an empty value.
/// Set a property to a failure with <see cref="ApiResult.Failure{T}(ApiError)"/> to simulate an error.
/// Each call appends its name to <see cref="Calls"/> and its arguments to the matching typed list, so a test
/// can assert both order and content. Set <see cref="Gate"/> to a task to hold every call until the test releases it.
/// </remarks>
internal sealed class FakeSocialDraftApiClient : ISocialDraftApiClient
{
    /// <summary>Gets the names of the methods called, in order, for example <c>UpdateAsync</c>.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>Gets or sets a task every call awaits before answering, or <see langword="null"/> to answer at once.</summary>
    public Task? Gate { get; set; }

    public ApiResult<PagedResponse<SocialDraftListItemResponse>> ListResult { get; set; } =
        ApiResult.Success(new PagedResponse<SocialDraftListItemResponse> { Items = [], PageNumber = 1, PageSize = 25, TotalCount = 0 });

    public ApiResult<SocialDraftPreviewResponse> PreviewResult { get; set; } =
        ApiResult.Success(new SocialDraftPreviewResponse { FacebookCaption = string.Empty, InstagramCaption = string.Empty, Warnings = [] });

    public ApiResult<SocialDraftCreatedResponse> CreateResult { get; set; } =
        ApiResult.Success(new SocialDraftCreatedResponse { Id = Guid.NewGuid() });

    public ApiResult<SocialDraftResponse> GetResult { get; set; } = ApiResult.Failure<SocialDraftResponse>(
        new ApiError(ApiErrorKind.NotFound, 404, null, "Not found", null, null));

    public ApiResult<IReadOnlyList<SocialDraftWarningResponse>> WarningsResult { get; set; } =
        ApiResult.Success<IReadOnlyList<SocialDraftWarningResponse>>([]);

    public ApiResult UpdateResult { get; set; } = ApiResult.Success();

    public ApiResult RefreshResult { get; set; } = ApiResult.Success();

    public ApiResult SetChannelStatusResult { get; set; } = ApiResult.Success();

    public ApiResult<IReadOnlyList<SocialLibraryPhotoResponse>> LibraryPhotosResult { get; set; } =
        ApiResult.Success<IReadOnlyList<SocialLibraryPhotoResponse>>([]);

    public ApiResult<SocialPhotoAddedResponse> AddLibraryPhotoResult { get; set; } =
        ApiResult.Success(new SocialPhotoAddedResponse { PhotoId = Guid.NewGuid() });

    public ApiResult<SocialPhotosUploadedResponse> UploadResult { get; set; } =
        ApiResult.Success(new SocialPhotosUploadedResponse { PhotoIds = [] });

    public ApiResult ReorderResult { get; set; } = ApiResult.Success();

    public ApiResult RemovePhotoResult { get; set; } = ApiResult.Success();

    public ApiResult<SocialPhotoDownload> PhotoResult { get; set; } =
        ApiResult.Success(new SocialPhotoDownload("photo.jpg", [1, 2, 3], "image/jpeg"));

    public ApiResult<SocialPhotoDownload> ZipResult { get; set; } =
        ApiResult.Success(new SocialPhotoDownload("photos.zip", [1, 2, 3], "application/zip"));

    public List<(string? Status, PagingOptions? Paging)> ListCalls { get; } = [];

    public List<CreateSocialDraftContract> PreviewCalls { get; } = [];

    public List<(CreateSocialDraftContract Request, string? IdempotencyKey)> CreateCalls { get; } = [];

    public List<Guid> GetCalls { get; } = [];

    public List<Guid> WarningsCalls { get; } = [];

    public List<(Guid Id, UpdateSocialDraftContract Request, string ETag)> UpdateCalls { get; } = [];

    public List<(Guid Id, string ETag)> RefreshCalls { get; } = [];

    public List<(Guid Id, string Channel, SetSocialChannelStatusContract Request, string ETag)> SetChannelStatusCalls { get; } = [];

    public List<Guid> LibraryPhotosCalls { get; } = [];

    public List<(Guid Id, Guid MediaAssetId)> AddLibraryPhotoCalls { get; } = [];

    public List<(Guid Id, IReadOnlyList<SocialPhotoUpload> Files)> UploadCalls { get; } = [];

    public List<(Guid Id, IReadOnlyList<Guid> PhotoIds)> ReorderCalls { get; } = [];

    public List<(Guid Id, Guid PhotoId)> RemovePhotoCalls { get; } = [];

    public List<(Guid Id, Guid PhotoId, bool Download)> PhotoCalls { get; } = [];

    public List<Guid> ZipCalls { get; } = [];

    public async Task<ApiResult<PagedResponse<SocialDraftListItemResponse>>> ListAsync(string? status, PagingOptions? paging = null, CancellationToken cancellationToken = default)
    {
        ListCalls.Add((status, paging));
        return await AnswerAsync(nameof(ListAsync), ListResult);
    }

    public async Task<ApiResult<SocialDraftPreviewResponse>> PreviewAsync(CreateSocialDraftContract request, CancellationToken cancellationToken = default)
    {
        PreviewCalls.Add(request);
        return await AnswerAsync(nameof(PreviewAsync), PreviewResult);
    }

    public async Task<ApiResult<SocialDraftCreatedResponse>> CreateAsync(CreateSocialDraftContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        CreateCalls.Add((request, idempotencyKey));
        return await AnswerAsync(nameof(CreateAsync), CreateResult);
    }

    public async Task<ApiResult<SocialDraftResponse>> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        GetCalls.Add(id);
        return await AnswerAsync(nameof(GetAsync), GetResult);
    }

    public async Task<ApiResult<IReadOnlyList<SocialDraftWarningResponse>>> GetWarningsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        WarningsCalls.Add(id);
        return await AnswerAsync(nameof(GetWarningsAsync), WarningsResult);
    }

    public async Task<ApiResult> UpdateAsync(Guid id, UpdateSocialDraftContract request, string eTag, CancellationToken cancellationToken = default)
    {
        UpdateCalls.Add((id, request, eTag));
        return await AnswerAsync(nameof(UpdateAsync), UpdateResult);
    }

    public async Task<ApiResult> RefreshAsync(Guid id, string eTag, CancellationToken cancellationToken = default)
    {
        RefreshCalls.Add((id, eTag));
        return await AnswerAsync(nameof(RefreshAsync), RefreshResult);
    }

    public async Task<ApiResult> SetChannelStatusAsync(Guid id, string channel, SetSocialChannelStatusContract request, string eTag, CancellationToken cancellationToken = default)
    {
        SetChannelStatusCalls.Add((id, channel, request, eTag));
        return await AnswerAsync(nameof(SetChannelStatusAsync), SetChannelStatusResult);
    }

    public async Task<ApiResult<IReadOnlyList<SocialLibraryPhotoResponse>>> ListLibraryPhotosAsync(Guid id, CancellationToken cancellationToken = default)
    {
        LibraryPhotosCalls.Add(id);
        return await AnswerAsync(nameof(ListLibraryPhotosAsync), LibraryPhotosResult);
    }

    public async Task<ApiResult<SocialPhotoAddedResponse>> AddLibraryPhotoAsync(Guid id, Guid mediaAssetId, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        AddLibraryPhotoCalls.Add((id, mediaAssetId));
        return await AnswerAsync(nameof(AddLibraryPhotoAsync), AddLibraryPhotoResult);
    }

    public async Task<ApiResult<SocialPhotosUploadedResponse>> UploadPhotosAsync(Guid id, IReadOnlyList<SocialPhotoUpload> files, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        UploadCalls.Add((id, files));
        return await AnswerAsync(nameof(UploadPhotosAsync), UploadResult);
    }

    public async Task<ApiResult> ReorderPhotosAsync(Guid id, IReadOnlyList<Guid> photoIds, CancellationToken cancellationToken = default)
    {
        ReorderCalls.Add((id, photoIds));
        return await AnswerAsync(nameof(ReorderPhotosAsync), ReorderResult);
    }

    public async Task<ApiResult> RemovePhotoAsync(Guid id, Guid photoId, CancellationToken cancellationToken = default)
    {
        RemovePhotoCalls.Add((id, photoId));
        return await AnswerAsync(nameof(RemovePhotoAsync), RemovePhotoResult);
    }

    public async Task<ApiResult<SocialPhotoDownload>> GetPhotoAsync(Guid id, Guid photoId, bool download, CancellationToken cancellationToken = default)
    {
        PhotoCalls.Add((id, photoId, download));
        return await AnswerAsync(nameof(GetPhotoAsync), PhotoResult);
    }

    public async Task<ApiResult<SocialPhotoDownload>> GetPhotosZipAsync(Guid id, CancellationToken cancellationToken = default)
    {
        ZipCalls.Add(id);
        return await AnswerAsync(nameof(GetPhotosZipAsync), ZipResult);
    }

    private async Task<T> AnswerAsync<T>(string name, T result)
    {
        Calls.Add(name);
        if (Gate is not null)
        {
            await Gate;
        }

        return result;
    }
}
