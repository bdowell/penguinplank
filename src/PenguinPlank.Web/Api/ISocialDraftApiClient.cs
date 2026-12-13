using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Marketing;

namespace PenguinPlank.Web.Api;

/// <summary>
/// Same-origin boundary for the Owner-only social content planner (<c>/api/v1/social-drafts</c>).
/// </summary>
/// <remarks>
/// Edits take the <c>ETag</c> from <see cref="SocialDraftResponse.ETag"/> and surface a changed draft as
/// <see cref="ApiErrorKind.StaleVersion"/>. Photo operations do not change the draft version. Mutations
/// accept an optional idempotency key so a resubmission after a lost connection is not applied twice.
/// </remarks>
public interface ISocialDraftApiClient
{
    /// <summary>Lists drafts.</summary>
    /// <param name="status">The filter: <c>all</c>, <c>needs-action</c> or <c>done</c>; <see langword="null"/> for the server default.</param>
    /// <param name="paging">Page and page size, or <see langword="null"/> for the server defaults.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>One page of draft rows.</returns>
    Task<ApiResult<PagedResponse<SocialDraftListItemResponse>>> ListAsync(string? status, PagingOptions? paging = null, CancellationToken cancellationToken = default);

    /// <summary>Previews the captions a create would save. Nothing is stored.</summary>
    /// <param name="request">The source and template.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The captions, availability and notices.</returns>
    Task<ApiResult<SocialDraftPreviewResponse>> PreviewAsync(CreateSocialDraftContract request, CancellationToken cancellationToken = default);

    /// <summary>Creates a draft.</summary>
    /// <param name="request">The source and template.</param>
    /// <param name="idempotencyKey">The key to reuse when resubmitting; a new one is generated when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The new draft's id.</returns>
    Task<ApiResult<SocialDraftCreatedResponse>> CreateAsync(CreateSocialDraftContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Reads a draft with its photos and warnings.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The draft, whose <see cref="SocialDraftResponse.ETag"/> is the token for a later edit.</returns>
    Task<ApiResult<SocialDraftResponse>> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Reads only a draft's warnings, for the check before copy or download.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The warnings.</returns>
    Task<ApiResult<IReadOnlyList<SocialDraftWarningResponse>>> GetWarningsAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Saves the captions and target date.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="request">The new values.</param>
    /// <param name="eTag">The version the owner saw.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or the error.</returns>
    Task<ApiResult> UpdateAsync(Guid id, UpdateSocialDraftContract request, string eTag, CancellationToken cancellationToken = default);

    /// <summary>Replaces both captions and the saved facts with the current details.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="eTag">The version the owner saw.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or the error.</returns>
    Task<ApiResult> RefreshAsync(Guid id, string eTag, CancellationToken cancellationToken = default);

    /// <summary>Records a channel's status by hand.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="channel">The channel route value: <c>facebook</c> or <c>instagram</c>.</param>
    /// <param name="request">The status and optional post URL.</param>
    /// <param name="eTag">The version the owner saw.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or the error.</returns>
    Task<ApiResult> SetChannelStatusAsync(Guid id, string channel, SetSocialChannelStatusContract request, string eTag, CancellationToken cancellationToken = default);

    /// <summary>Lists the library photos that may be added to a draft.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The eligible photos.</returns>
    Task<ApiResult<IReadOnlyList<SocialLibraryPhotoResponse>>> ListLibraryPhotosAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Adds a library photo to a draft.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="mediaAssetId">The library asset.</param>
    /// <param name="idempotencyKey">The key to reuse when resubmitting; a new one is generated when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The new photo row id.</returns>
    Task<ApiResult<SocialPhotoAddedResponse>> AddLibraryPhotoAsync(Guid id, Guid mediaAssetId, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Uploads one or more photos in a single multipart request.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="files">The images, in upload order. At least one is required.</param>
    /// <param name="idempotencyKey">The key to reuse when resubmitting; a new one is generated when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The new photo ids, in upload order.</returns>
    Task<ApiResult<SocialPhotosUploadedResponse>> UploadPhotosAsync(Guid id, IReadOnlyList<SocialPhotoUpload> files, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Sets the photo order.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="photoIds">Every photo id once, in the new order.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or the error.</returns>
    Task<ApiResult> ReorderPhotosAsync(Guid id, IReadOnlyList<Guid> photoIds, CancellationToken cancellationToken = default);

    /// <summary>Removes a photo from a draft.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="photoId">The photo row.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or the error.</returns>
    Task<ApiResult> RemovePhotoAsync(Guid id, Guid photoId, CancellationToken cancellationToken = default);

    /// <summary>Reads a photo's bytes, for the editor preview or an ordered-name download.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="photoId">The photo row.</param>
    /// <param name="download">
    /// <see langword="true"/> to ask for the ordered download file name; <see langword="false"/> for the inline preview.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The bytes with the server file name, or the photo id when the server sent none.</returns>
    Task<ApiResult<SocialPhotoDownload>> GetPhotoAsync(Guid id, Guid photoId, bool download, CancellationToken cancellationToken = default);

    /// <summary>Reads all of a draft's photos, in order, as one zip.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The zip bytes with the server file name, or the draft id when the server sent none.</returns>
    Task<ApiResult<SocialPhotoDownload>> GetPhotosZipAsync(Guid id, CancellationToken cancellationToken = default);
}
