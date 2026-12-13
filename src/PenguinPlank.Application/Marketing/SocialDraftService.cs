using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Media;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace PenguinPlank.Application.Marketing;

/// <summary>
/// The content planner's use cases. Every one requires the Owner role. Captions are written only by
/// <see cref="CreateAsync"/>, <see cref="RefreshAsync"/> and the Owner's own <see cref="UpdateAsync"/>; a draft's
/// snapshot is serialized from <see cref="SocialPublicFacts"/> only.
/// </summary>
public sealed class SocialDraftService
{
    /// <summary>The warning code used when a restock draft uses spotlight wording.</summary>
    public const string SpotlightWarningCode = "SpotlightWording";

    /// <summary>The longest caption the service accepts.</summary>
    public const int MaxCaptionLength = 10_000;

    /// <summary>The longest stored source label.</summary>
    public const int MaxSourceLabelLength = 200;

    private const string FallbackSourceLabel = "Social post";
    private const string ForbiddenMessage = "Only the owner can use the content planner.";
    private const string PhotoLimitMessage = "A draft can hold at most 10 photos.";
    private const string CreatedPrefix = "created:";
    private const string PhotoPrefix = "photo:";
    private const string RejectedPrefix = "rejected:";

    private readonly ISocialDraftStore _drafts;
    private readonly ISocialSourceReader _sources;
    private readonly ISocialLibraryPhotoReader _library;
    private readonly ISocialPhotoStore _photos;
    private readonly SocialAvailabilityService _availability;
    private readonly IdempotencyPipeline _idempotency;
    private readonly IIdentifierGenerator _ids;
    private readonly TimeProvider _clock;

    /// <summary>Initializes the service.</summary>
    /// <param name="drafts">Draft and photo row persistence.</param>
    /// <param name="sources">Reads the public facts of a source.</param>
    /// <param name="library">Reads library photos linked to a source.</param>
    /// <param name="photos">The private store for uploaded photos.</param>
    /// <param name="availability">Evaluates variant availability.</param>
    /// <param name="idempotency">The idempotency pipeline for creates and uploads.</param>
    /// <param name="ids">Generates new ids.</param>
    /// <param name="clock">The time source.</param>
    public SocialDraftService(
        ISocialDraftStore drafts,
        ISocialSourceReader sources,
        ISocialLibraryPhotoReader library,
        ISocialPhotoStore photos,
        SocialAvailabilityService availability,
        IdempotencyPipeline idempotency,
        IIdentifierGenerator ids,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(photos);
        ArgumentNullException.ThrowIfNull(availability);
        ArgumentNullException.ThrowIfNull(idempotency);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(clock);
        _drafts = drafts;
        _sources = sources;
        _library = library;
        _photos = photos;
        _availability = availability;
        _idempotency = idempotency;
        _ids = ids;
        _clock = clock;
    }

    /// <summary>Builds the captions, availability and warnings a create would produce. Stores nothing.</summary>
    /// <param name="request">What to build from.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result<SocialDraftPreview>> PreviewAsync(
        CreateSocialDraftRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<SocialDraftPreview>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        Result validation = ValidateRequest(request);
        if (validation.IsFailure)
        {
            return Result.Failure<SocialDraftPreview>(validation.Error);
        }

        Result<ResolvedSource> resolved = await ResolveAsync(
            request.SourceType, request.SourceId, request.VariantId, request.Template, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result.Failure<SocialDraftPreview>(resolved.Error);
        }

        if (ValidateResolvedVariant(request, resolved.Value.Info) is { IsFailure: true } mismatch)
        {
            return Result.Failure<SocialDraftPreview>(mismatch.Error);
        }

        var warnings = new List<SocialDraftWarning>();
        if (SpotlightWarning(request.Template, resolved.Value.Facts.Availability, resolved.Value.AvailabilityReason) is { } spotlight)
        {
            warnings.Add(spotlight);
        }

        return Result.Success(new SocialDraftPreview(
            SocialCaptionBuilder.Build(request.Template, resolved.Value.Facts, SocialChannel.Facebook),
            SocialCaptionBuilder.Build(request.Template, resolved.Value.Facts, SocialChannel.Instagram),
            resolved.Value.Facts.Availability,
            warnings));
    }

    /// <summary>Creates a draft idempotently, filling captions and the snapshot from the public facts only.</summary>
    /// <param name="request">What to create from.</param>
    /// <param name="idempotencyKey">The caller's idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new draft's id. A replayed key returns the id of the draft the first call created.</returns>
    public async Task<Result<Guid>> CreateAsync(
        CreateSocialDraftRequest request, string? idempotencyKey, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        Result validation = ValidateRequest(request);
        if (validation.IsFailure)
        {
            return Result.Failure<Guid>(validation.Error);
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "A valid idempotency key is required.");
        }

        CreateSocialDraftRequest normalized = request with { VariantId = ReaderVariantId(request.SourceType, request.VariantId) };
        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotency.ExecuteAsync(
            new IdempotencyKey(idempotencyKey),
            Caller.FromActor(actor),
            new Operation("CreateSocialDraft"),
            PayloadHasher.Compute(JsonSerializer.Serialize(normalized)),
            async token =>
            {
                Result<Guid> created = await CreateCoreAsync(normalized, token).ConfigureAwait(false);
                return new CommandExecution<Result<Guid>>(created, ReferenceFor(CreatedPrefix, created));
            },
            cancellationToken).ConfigureAwait(false);

        return ToResult(outcome, CreatedPrefix);
    }

    /// <summary>Lists drafts for the Owner.</summary>
    /// <param name="filter">The status filter.</param>
    /// <param name="page">The page request.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result<Page<SocialDraftSummary>>> ListAsync(
        SocialDraftFilter filter, PageRequest page, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<Page<SocialDraftSummary>>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        if (!Enum.IsDefined(filter))
        {
            return Result.Failure<Page<SocialDraftSummary>>(ErrorCode.Validation, "The status filter is not recognized.");
        }

        return await _drafts.ListAsync(filter, page, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets a draft, its photos and warnings computed against freshly read facts. Never changes a caption.
    /// </summary>
    /// <param name="id">The draft id.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result<SocialDraftDetails>> GetAsync(Guid id, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<SocialDraftDetails>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        Result<SocialDraftWithPhotos> loaded = await _drafts.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<SocialDraftDetails>(loaded.Error);
        }

        Result<WarningCheck> check = await CheckAsync(loaded.Value.Draft, cancellationToken).ConfigureAwait(false);
        return check.IsFailure
            ? Result.Failure<SocialDraftDetails>(check.Error)
            : Result.Success(new SocialDraftDetails(
                loaded.Value.Draft, loaded.Value.Photos, check.Value.Warnings, check.Value.SourceExists));
    }

    /// <summary>Re-checks a draft against the current facts. Used before copy or download.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result<IReadOnlyList<SocialDraftWarning>>> GetWarningsAsync(
        Guid id, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<IReadOnlyList<SocialDraftWarning>>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        Result<SocialDraftWithPhotos> loaded = await _drafts.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<IReadOnlyList<SocialDraftWarning>>(loaded.Error);
        }

        Result<WarningCheck> check = await CheckAsync(loaded.Value.Draft, cancellationToken).ConfigureAwait(false);
        return check.IsFailure
            ? Result.Failure<IReadOnlyList<SocialDraftWarning>>(check.Error)
            : Result.Success(check.Value.Warnings);
    }

    /// <summary>Saves both captions and the target date, and nothing else, under the last-read version.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="request">The new captions and target date.</param>
    /// <param name="eTag">The If-Match token from the last read.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new ETag.</returns>
    public async Task<Result<string>> UpdateAsync(
        Guid id, UpdateSocialDraftRequest request, string? eTag, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<string>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        if (id == Guid.Empty)
        {
            return Result.Failure<string>(ErrorCode.Validation, "A draft is required.");
        }

        if (request.FacebookCaption is null || request.InstagramCaption is null
            || request.FacebookCaption.Length > MaxCaptionLength || request.InstagramCaption.Length > MaxCaptionLength)
        {
            return Result.Failure<string>(
                ErrorCode.Validation,
                string.Create(CultureInfo.InvariantCulture, $"Each caption must be at most {MaxCaptionLength} characters."));
        }

        if (!TryVersion(eTag, out byte[] version))
        {
            return Result.Failure<string>(ErrorCode.StaleVersion, "Reload the draft before saving.");
        }

        Result<byte[]> saved = await _drafts.UpdateContentAsync(
            id,
            request.FacebookCaption,
            request.InstagramCaption,
            request.TargetDate,
            version,
            _clock.GetUtcNow(),
            cancellationToken).ConfigureAwait(false);
        return ToETag(saved);
    }

    /// <summary>Records one channel's status and optional post URL. Changes nothing else.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="channel">The channel to change.</param>
    /// <param name="status">The new status.</param>
    /// <param name="postUrl">The optional live post URL.</param>
    /// <param name="eTag">The If-Match token from the last read.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new ETag.</returns>
    public async Task<Result<string>> SetChannelStatusAsync(
        Guid id,
        SocialChannel channel,
        SocialChannelStatus status,
        string? postUrl,
        string? eTag,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<string>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        if (id == Guid.Empty || !Enum.IsDefined(channel))
        {
            return Result.Failure<string>(ErrorCode.Validation, "A draft and a channel are required.");
        }

        Result<string?> url = SocialStatusPolicy.Validate(status, postUrl);
        if (url.IsFailure)
        {
            return Result.Failure<string>(url.Error);
        }

        if (!TryVersion(eTag, out byte[] version))
        {
            return Result.Failure<string>(ErrorCode.StaleVersion, "Reload the draft before saving.");
        }

        Result<byte[]> saved = await _drafts.UpdateChannelStatusAsync(
            id, channel, status, url.Value, _clock.GetUtcNow(), version, cancellationToken).ConfigureAwait(false);
        return ToETag(saved);
    }

    /// <summary>Rebuilds both captions and the snapshot from the current facts, replacing the Owner's edits.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="eTag">The If-Match token from the last read.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new ETag.</returns>
    public async Task<Result<string>> RefreshAsync(Guid id, string? eTag, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<string>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        if (!TryVersion(eTag, out byte[] version))
        {
            return Result.Failure<string>(ErrorCode.StaleVersion, "Reload the draft before refreshing.");
        }

        Result<SocialDraftWithPhotos> loaded = await _drafts.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<string>(loaded.Error);
        }

        SocialDraft draft = loaded.Value.Draft;
        Result<ResolvedSource> resolved = await ResolveAsync(
            draft.SourceType, draft.SourceId, draft.VariantId, draft.Template, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result.Failure<string>(resolved.Error);
        }

        SocialPublicFacts facts = resolved.Value.Facts;
        Result<byte[]> saved = await _drafts.ReplaceContentAsync(
            id,
            SocialCaptionBuilder.Build(draft.Template, facts, SocialChannel.Facebook),
            SocialCaptionBuilder.Build(draft.Template, facts, SocialChannel.Instagram),
            SocialFactsSnapshotSerializer.Serialize(facts),
            version,
            _clock.GetUtcNow(),
            cancellationToken).ConfigureAwait(false);
        return ToETag(saved);
    }

    /// <summary>Lists the library photos that may be attached to a draft.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result<IReadOnlyList<SocialLibraryPhoto>>> ListLibraryPhotosAsync(
        Guid id, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<IReadOnlyList<SocialLibraryPhoto>>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        Result<SocialDraftWithPhotos> loaded = await _drafts.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<IReadOnlyList<SocialLibraryPhoto>>(loaded.Error);
        }

        SocialDraft draft = loaded.Value.Draft;
        return await _library.ListEligibleAsync(draft.SourceType, draft.SourceId, draft.VariantId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds an eligible library photo at the end of the draft's photos. Does not change the draft row.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="mediaAssetId">The library <c>MediaAsset</c> to reference.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new photo row's id.</returns>
    public async Task<Result<Guid>> AddLibraryPhotoAsync(
        Guid id, Guid mediaAssetId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        if (mediaAssetId == Guid.Empty)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "A library photo is required.");
        }

        Result<SocialDraftWithPhotos> loaded = await _drafts.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<Guid>(loaded.Error);
        }

        SocialDraft draft = loaded.Value.Draft;
        int count = loaded.Value.Photos.Count;
        if (!SocialPhotoOrderPolicy.CanAdd(count))
        {
            return Result.Failure<Guid>(ErrorCode.Validation, PhotoLimitMessage);
        }

        Result<IReadOnlyList<SocialLibraryPhoto>> eligible = await _library.ListEligibleAsync(
            draft.SourceType, draft.SourceId, draft.VariantId, cancellationToken).ConfigureAwait(false);
        if (eligible.IsFailure)
        {
            return Result.Failure<Guid>(eligible.Error);
        }

        SocialLibraryPhoto? chosen = eligible.Value.FirstOrDefault(photo => photo.MediaAssetId == mediaAssetId);
        if (chosen is null)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "That photo is not available for this draft.");
        }

        DateTimeOffset now = _clock.GetUtcNow();
        var row = new SocialDraftPhoto
        {
            Id = _ids.NewId(),
            SocialDraftId = id,
            SortOrder = count,
            MediaAssetId = chosen.MediaAssetId,
            StorageKey = null,
            MimeType = chosen.MimeType,
            SizeBytes = chosen.SizeBytes,
            Checksum = chosen.Checksum,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        Result added = await _drafts.AddPhotoAsync(row, SocialPhotoOrderPolicy.MaxPhotos, cancellationToken).ConfigureAwait(false);
        return added.IsFailure ? Result.Failure<Guid>(added.Error) : Result.Success(row.Id);
    }

    /// <summary>
    /// Stores uploaded photos privately and adds them to the draft. Each file is idempotent on its own under the key
    /// <c>{key}:{index}</c>, so a retry after a partial failure replays the files already added.
    /// </summary>
    /// <param name="id">The draft id.</param>
    /// <param name="uploads">The files, in the order to add them.</param>
    /// <param name="idempotencyKey">The caller's idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new photo row ids in upload order.</returns>
    public async Task<Result<IReadOnlyList<Guid>>> UploadPhotosAsync(
        Guid id,
        IReadOnlyList<MediaUpload> uploads,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uploads);
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<IReadOnlyList<Guid>>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        if (uploads.Count == 0)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ErrorCode.Validation, "Choose at least one photo.");
        }

        if (!SocialPhotoOrderPolicy.CanAdd(0, uploads.Count))
        {
            return Result.Failure<IReadOnlyList<Guid>>(ErrorCode.Validation, PhotoLimitMessage);
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey)
            || FileKey(idempotencyKey, SocialPhotoOrderPolicy.MaxPhotos).Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ErrorCode.Validation, "A valid idempotency key is required.");
        }

        Result<SocialDraftWithPhotos> loaded = await _drafts.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(loaded.Error);
        }

        if (!SocialPhotoOrderPolicy.CanAdd(loaded.Value.Photos.Count, uploads.Count))
        {
            return Result.Failure<IReadOnlyList<Guid>>(ErrorCode.Validation, PhotoLimitMessage);
        }

        var added = new List<Guid>(uploads.Count);
        for (int index = 0; index < uploads.Count; index++)
        {
            MediaUpload upload = uploads[index];
            IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotency.ExecuteAsync(
                new IdempotencyKey(FileKey(idempotencyKey, index)),
                Caller.FromActor(actor),
                new Operation("UploadSocialPhoto"),
                PayloadHasher.Compute(string.Create(
                    CultureInfo.InvariantCulture, $"{id:N}|{index}|{upload.DeclaredSizeBytes}|{upload.ClaimedContentType}")),
                async token =>
                {
                    Result<Guid> stored = await StoreUploadAsync(id, upload, token).ConfigureAwait(false);
                    return new CommandExecution<Result<Guid>>(stored, ReferenceFor(PhotoPrefix, stored));
                },
                cancellationToken).ConfigureAwait(false);

            Result<Guid> fileResult = ToResult(outcome, PhotoPrefix);
            if (fileResult.IsFailure)
            {
                return Result.Failure<IReadOnlyList<Guid>>(fileResult.Error);
            }

            added.Add(fileResult.Value);
        }

        return Result.Success<IReadOnlyList<Guid>>(added);
    }

    /// <summary>
    /// Sets the photo order. The requested ids must be exactly the draft's photos. Does not change the draft row.
    /// A request that is not a permutation fails with <see cref="ErrorCode.Validation"/> (see the task report: there is
    /// no conflict error code yet).
    /// </summary>
    /// <param name="id">The draft id.</param>
    /// <param name="photoIds">The photo ids in the new order.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result> ReorderPhotosAsync(
        Guid id, IReadOnlyList<Guid> photoIds, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photoIds);
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure(ErrorCode.Forbidden, ForbiddenMessage);
        }

        Result<SocialDraftWithPhotos> loaded = await _drafts.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure(loaded.Error);
        }

        IReadOnlyList<Guid> current = [.. loaded.Value.Photos.OrderBy(photo => photo.SortOrder).Select(photo => photo.Id)];
        Result<IReadOnlyList<Guid>> order = SocialPhotoOrderPolicy.Reorder(current, photoIds);
        if (order.IsFailure)
        {
            return Result.Failure(order.Error);
        }

        return await _drafts.ReorderPhotosAsync(id, order.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes a photo from the draft. An uploaded photo's private file is deleted; a library photo's
    /// <c>MediaAsset</c> is never touched. Does not change the draft row.
    /// </summary>
    /// <param name="id">The draft id.</param>
    /// <param name="photoId">The photo row id.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result> RemovePhotoAsync(Guid id, Guid photoId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure(ErrorCode.Forbidden, ForbiddenMessage);
        }

        Result<SocialDraftWithPhotos> loaded = await _drafts.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure(loaded.Error);
        }

        SocialDraftPhoto? photo = loaded.Value.Photos.FirstOrDefault(candidate => candidate.Id == photoId);
        if (photo is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The photo is not on this draft.");
        }

        Result removed = await _drafts.RemovePhotoAsync(id, photoId, cancellationToken).ConfigureAwait(false);
        if (removed.IsFailure)
        {
            return removed;
        }

        if (photo.StorageKey is { } storageKey)
        {
            // The row is already gone, so the file is unreachable. A failed delete leaves an orphan for the
            // storage cleanup and must not make the removal look like it failed. CancellationToken.None so a
            // cancelled request still cleans up.
            _ = await _photos.DeleteAsync(new StorageKey(storageKey), CancellationToken.None).ConfigureAwait(false);
        }

        return Result.Success();
    }

    /// <summary>Opens one photo with its ordered download name. The caller disposes the result.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="photoId">The photo row id.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result<SocialPhotoFile>> OpenPhotoAsync(
        Guid id, Guid photoId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<SocialPhotoFile>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        Result<SocialDraftWithPhotos> loaded = await _drafts.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<SocialPhotoFile>(loaded.Error);
        }

        IReadOnlyList<SocialDraftPhoto> ordered = OrderedPhotos(loaded.Value);
        int index = ordered.ToList().FindIndex(candidate => candidate.Id == photoId);
        if (index < 0)
        {
            return Result.Failure<SocialPhotoFile>(ErrorCode.NotFound, "The photo is not on this draft.");
        }

        return await OpenFileAsync(loaded.Value.Draft, ordered[index], index + 1, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Opens every photo in order with ordered download names. The caller disposes every file.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result<IReadOnlyList<SocialPhotoFile>>> OpenAllPhotosAsync(
        Guid id, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOwner(actor))
        {
            return Result.Failure<IReadOnlyList<SocialPhotoFile>>(ErrorCode.Forbidden, ForbiddenMessage);
        }

        Result<SocialDraftWithPhotos> loaded = await _drafts.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<IReadOnlyList<SocialPhotoFile>>(loaded.Error);
        }

        IReadOnlyList<SocialDraftPhoto> ordered = OrderedPhotos(loaded.Value);
        if (ordered.Count == 0)
        {
            return Result.Failure<IReadOnlyList<SocialPhotoFile>>(ErrorCode.Validation, "This draft has no photos to download.");
        }

        var opened = new List<SocialPhotoFile>(ordered.Count);
        try
        {
            for (int index = 0; index < ordered.Count; index++)
            {
                Result<SocialPhotoFile> file = await OpenFileAsync(
                    loaded.Value.Draft, ordered[index], index + 1, cancellationToken).ConfigureAwait(false);
                if (file.IsFailure)
                {
                    DisposeAll(opened);
                    return Result.Failure<IReadOnlyList<SocialPhotoFile>>(file.Error);
                }

                opened.Add(file.Value);
            }
        }
        catch
        {
            DisposeAll(opened);
            throw;
        }

        return Result.Success<IReadOnlyList<SocialPhotoFile>>(opened);
    }

    private static bool IsOwner(ActorContext actor) => actor.Role == Role.Owner;

    private static string FileKey(string key, int index) => string.Create(CultureInfo.InvariantCulture, $"{key}:{index}");

    private static bool TryVersion(string? eTag, out byte[] version)
    {
        version = [];
        return eTag is not null && ETag.TryParse(eTag, out version) && version.Length == 8;
    }

    private static Result<string> ToETag(Result<byte[]> saved)
    {
        return saved.IsFailure ? Result.Failure<string>(saved.Error) : Result.Success(ETag.Encode(saved.Value));
    }

    private static Guid? ReaderVariantId(SocialSourceType sourceType, Guid? variantId)
    {
        return sourceType == SocialSourceType.Product && variantId is { } id && id != Guid.Empty ? id : null;
    }

    private static IReadOnlyList<SocialDraftPhoto> OrderedPhotos(SocialDraftWithPhotos draft)
    {
        return [.. draft.Photos.OrderBy(photo => photo.SortOrder)];
    }

    private static void DisposeAll(List<SocialPhotoFile> files)
    {
        foreach (SocialPhotoFile file in files)
        {
            file.Dispose();
        }
    }

    private static Result ValidateRequest(CreateSocialDraftRequest request)
    {
        if (!Enum.IsDefined(request.SourceType) || !Enum.IsDefined(request.Template) || request.SourceId == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "A source and a template are required.");
        }

        bool isEvent = request.SourceType == SocialSourceType.Event;
        if (isEvent != (request.Template == SocialTemplate.MarketAnnouncement))
        {
            return Result.Failure(ErrorCode.Validation, "That template does not fit this source.");
        }

        if (request.SourceType == SocialSourceType.Product
            && request.Template == SocialTemplate.ProductRestock
            && (request.VariantId is null || request.VariantId == Guid.Empty))
        {
            return Result.Failure(ErrorCode.Validation, "Choose one of the product's variants for a product restock.");
        }

        return Result.Success();
    }

    // The reader validates that the chosen variant belongs to the product; this also rejects a reader answer for a
    // different variant than the one requested, so a restock never evaluates stock for the wrong variant.
    private static Result ValidateResolvedVariant(CreateSocialDraftRequest request, SocialSourceInfo info)
    {
        bool isProductRestock = request.SourceType == SocialSourceType.Product && request.Template == SocialTemplate.ProductRestock;
        return isProductRestock && info.VariantId != request.VariantId
            ? Result.Failure(ErrorCode.Validation, "Choose a variant that belongs to this product.")
            : Result.Success();
    }

    private static SocialDraftWarning? SpotlightWarning(SocialTemplate template, AvailabilityState? state, string? reason)
    {
        if (template != SocialTemplate.ProductRestock || state == AvailabilityState.Available)
        {
            return null;
        }

        string description = (state ?? AvailabilityState.Unknown) switch
        {
            AvailabilityState.OutOfStock => "out of stock",
            AvailabilityState.Stale => "out of date",
            _ => "unknown",
        };
        string message = $"Availability is {description}, so this draft uses a product spotlight instead of a restock announcement.";
        if (!string.IsNullOrWhiteSpace(reason))
        {
            message += " " + reason.Trim();
        }

        return new SocialDraftWarning(SpotlightWarningCode, message);
    }

    private static Result<Guid> ToResult(IdempotencyPipelineResult<Result<Guid>> outcome, string prefix)
    {
        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<Guid>(conflict);
        }

        if (outcome.WasExecuted)
        {
            return outcome.Value;
        }

        string? stored = outcome.StoredResult?.Value;
        if (stored is not null && stored.StartsWith(prefix, StringComparison.Ordinal)
            && Guid.TryParseExact(stored[prefix.Length..], "N", out Guid id))
        {
            return Result.Success(id);
        }

        if (stored is not null && stored.StartsWith(RejectedPrefix, StringComparison.Ordinal)
            && Enum.TryParse(stored[RejectedPrefix.Length..], out ErrorCode code) && code != ErrorCode.None)
        {
            return Result.Failure<Guid>(code, "The original request was rejected. Check the details and try again.");
        }

        return Result.Failure<Guid>(ErrorCode.Validation, "The original request has not completed; reload before retrying.");
    }

    private static ResultRef ReferenceFor(string prefix, Result<Guid> result)
    {
        return new ResultRef(result.IsSuccess
            ? prefix + result.Value.ToString("N", CultureInfo.InvariantCulture)
            : RejectedPrefix + result.Error.Code);
    }

    private async Task<Result<Guid>> CreateCoreAsync(CreateSocialDraftRequest request, CancellationToken cancellationToken)
    {
        Result<ResolvedSource> resolved = await ResolveAsync(
            request.SourceType, request.SourceId, request.VariantId, request.Template, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result.Failure<Guid>(resolved.Error);
        }

        Result variant = ValidateResolvedVariant(request, resolved.Value.Info);
        if (variant.IsFailure)
        {
            return Result.Failure<Guid>(variant.Error);
        }

        SocialSourceInfo info = resolved.Value.Info;
        SocialPublicFacts facts = resolved.Value.Facts;
        DateTimeOffset now = _clock.GetUtcNow();
        var draft = new SocialDraft
        {
            Id = _ids.NewId(),
            SourceType = request.SourceType,
            SourceId = request.SourceId,
            VariantId = info.VariantId,
            Template = request.Template,
            SourceLabel = NormalizeLabel(info.SourceLabel),
            TargetDate = info.DefaultTargetDate,
            FacebookCaption = SocialCaptionBuilder.Build(request.Template, facts, SocialChannel.Facebook),
            InstagramCaption = SocialCaptionBuilder.Build(request.Template, facts, SocialChannel.Instagram),
            FacebookStatus = SocialChannelStatus.Draft,
            InstagramStatus = SocialChannelStatus.Draft,
            FactsSnapshot = SocialFactsSnapshotSerializer.Serialize(facts),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        Result inserted = await _drafts.InsertAsync(draft, cancellationToken).ConfigureAwait(false);
        return inserted.IsFailure ? Result.Failure<Guid>(inserted.Error) : Result.Success(draft.Id);
    }

    private static string NormalizeLabel(string? label)
    {
        string trimmed = label?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return FallbackSourceLabel;
        }

        return trimmed.Length > MaxSourceLabelLength ? trimmed[..MaxSourceLabelLength] : trimmed;
    }

    // Reads the source and works out availability. The facts returned are the allowlist and nothing else:
    // availability is set here from the availability service, never taken from the reader.
    private async Task<Result<ResolvedSource>> ResolveAsync(
        SocialSourceType sourceType,
        Guid sourceId,
        Guid? variantId,
        SocialTemplate template,
        CancellationToken cancellationToken)
    {
        Result<SocialSourceInfo> read = await _sources.ReadAsync(
            sourceType, sourceId, ReaderVariantId(sourceType, variantId), cancellationToken).ConfigureAwait(false);
        if (read.IsFailure)
        {
            return Result.Failure<ResolvedSource>(read.Error);
        }

        SocialSourceInfo info = read.Value;
        SocialAvailabilityResult? availability = null;
        if (template == SocialTemplate.ProductRestock)
        {
            availability = info.VariantId is { } evaluatedVariant
                ? await _availability.EvaluateAsync(evaluatedVariant, cancellationToken).ConfigureAwait(false)
                : new SocialAvailabilityResult(AvailabilityState.Unknown, "No variant is chosen, so stock cannot be checked.");
        }

        SocialPublicFacts facts = info.Facts with { Availability = availability?.State };
        return Result.Success(new ResolvedSource(info, facts, availability?.Reason));
    }

    private async Task<Result<WarningCheck>> CheckAsync(SocialDraft draft, CancellationToken cancellationToken)
    {
        bool snapshotReadable = SocialFactsSnapshotSerializer.TryDeserialize(draft.FactsSnapshot, out SocialPublicFacts? parsed);
        SocialPublicFacts snapshot = parsed ?? new SocialPublicFacts();

        Result<ResolvedSource> resolved = await ResolveAsync(
            draft.SourceType, draft.SourceId, draft.VariantId, draft.Template, cancellationToken).ConfigureAwait(false);
        bool sourceExists = true;
        SocialPublicFacts current = new();
        if (resolved.IsSuccess)
        {
            current = resolved.Value.Facts;
        }
        else if (resolved.Error.Code == ErrorCode.NotFound)
        {
            sourceExists = false;
        }
        else
        {
            return Result.Failure<WarningCheck>(resolved.Error);
        }

        var warnings = new List<SocialDraftWarning>();
        if (snapshotReadable && SpotlightWarning(draft.Template, snapshot.Availability, reason: null) is { } spotlight)
        {
            warnings.Add(spotlight);
        }

        warnings.AddRange(SocialFactsComparer.Compare(snapshot, current, sourceExists)
            .Select(warning => new SocialDraftWarning(warning.Code.ToString(), warning.Message)));
        return Result.Success(new WarningCheck(sourceExists, warnings));
    }

    private async Task<Result<Guid>> StoreUploadAsync(Guid draftId, MediaUpload upload, CancellationToken cancellationToken)
    {
        Result<int> count = await _drafts.CountPhotosAsync(draftId, cancellationToken).ConfigureAwait(false);
        if (count.IsFailure)
        {
            return Result.Failure<Guid>(count.Error);
        }

        if (!SocialPhotoOrderPolicy.CanAdd(count.Value))
        {
            return Result.Failure<Guid>(ErrorCode.Validation, PhotoLimitMessage);
        }

        Result<StoredMedia> stored = await _photos.SaveAsync(upload, cancellationToken).ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return Result.Failure<Guid>(stored.Error);
        }

        DateTimeOffset now = _clock.GetUtcNow();
        var row = new SocialDraftPhoto
        {
            Id = _ids.NewId(),
            SocialDraftId = draftId,
            SortOrder = count.Value,
            MediaAssetId = null,
            StorageKey = stored.Value.StorageKey.Value,
            MimeType = stored.Value.ContentType,
            SizeBytes = stored.Value.SizeBytes,
            Checksum = stored.Value.Checksum,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        // The file is written first, then the row. A row that fails is undone by deleting the file, so no
        // unreachable private file is left behind.
        Result added;
        try
        {
            added = await _drafts.AddPhotoAsync(row, SocialPhotoOrderPolicy.MaxPhotos, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _ = await _photos.DeleteAsync(stored.Value.StorageKey, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        if (added.IsFailure)
        {
            _ = await _photos.DeleteAsync(stored.Value.StorageKey, CancellationToken.None).ConfigureAwait(false);
            return Result.Failure<Guid>(added.Error);
        }

        return Result.Success(row.Id);
    }

    private async Task<Result<SocialPhotoFile>> OpenFileAsync(
        SocialDraft draft, SocialDraftPhoto photo, int position, CancellationToken cancellationToken)
    {
        Result<MediaContent> content;
        if (photo.MediaAssetId is { } mediaAssetId)
        {
            content = await _library.OpenAsync(mediaAssetId, cancellationToken).ConfigureAwait(false);
        }
        else if (photo.StorageKey is { } storageKey)
        {
            content = await _photos.OpenAsync(new StorageKey(storageKey), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            return Result.Failure<SocialPhotoFile>(ErrorCode.NotFound, "The photo file was not found.");
        }

        if (content.IsFailure)
        {
            return Result.Failure<SocialPhotoFile>(content.Error);
        }

        string fileName = SocialPhotoFileName.For(position, draft.SourceLabel, photo.MimeType);
        return Result.Success(new SocialPhotoFile(content.Value, fileName, position));
    }

    private sealed record ResolvedSource(SocialSourceInfo Info, SocialPublicFacts Facts, string? AvailabilityReason);

    private sealed record WarningCheck(bool SourceExists, IReadOnlyList<SocialDraftWarning> Warnings);
}
