using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Api.Composition;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Application.Media;
using PenguinPlank.Contracts.Marketing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// The Owner-only content planner routes under <c>/api/v1/social-drafts</c>. Every route, including photo content and the
/// zip, requires the Owner role, so anonymous callers get 401 and Staff get 403. Photos never go through
/// <c>/api/v1/media</c>. The endpoints only map HTTP onto <see cref="SocialDraftService"/>; every rule lives there.
/// </summary>
public static class SocialDraftEndpoints
{
    /// <summary>The route prefix.</summary>
    public const string RoutePrefix = "/api/v1/social-drafts";

    /// <summary>The multipart field that carries each uploaded photo.</summary>
    public const string UploadFieldName = "files";

    private const string ZipFileName = "post-photos.zip";

    /// <summary>Maps the endpoints.</summary>
    /// <param name="routes">The route builder.</param>
    /// <returns>The same builder.</returns>
    public static IEndpointRouteBuilder MapSocialDraftEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        RouteGroupBuilder group = routes.MapGroup(RoutePrefix)
            .WithTags("Social drafts")
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapGet("/", ListAsync).WithSummary("List drafts. Query: status (all, needs-action, done), page, pageSize.");
        group.MapGet("/preview", PreviewAsync).WithSummary("Show the captions, availability and warnings a create would give. Stores nothing.");
        group.MapPost("/", CreateAsync).WithSummary("Create a draft from a source (Idempotency-Key required).");
        group.MapGet("/{id:guid}", GetAsync).WithSummary("Get a draft with its photos and warnings. Sets the ETag.");
        group.MapGet("/{id:guid}/warnings", GetWarningsAsync).WithSummary("Re-check the draft against the current details.");
        group.MapPut("/{id:guid}", UpdateAsync).WithSummary("Save both captions and the target date (If-Match required).");
        group.MapPost("/{id:guid}/refresh", RefreshAsync).WithSummary("Replace both captions and the saved details from the current ones (If-Match required).");
        group.MapPut("/{id:guid}/channels/{channel}/status", SetStatusAsync).WithSummary("Record one channel's status and optional post URL (If-Match required).");
        group.MapGet("/{id:guid}/library-photos", ListLibraryPhotosAsync).WithSummary("List the library photos that can be added.");
        group.MapPost("/{id:guid}/photos/library", AddLibraryPhotoAsync).WithSummary("Add a library photo at the end.");
        group.MapPost("/{id:guid}/photos", UploadPhotosAsync).DisableAntiforgery()
            .RequireRateLimiting(RateLimitingOptions.CostlyPolicyName)
            .WithSummary("Upload one or more photos as multipart field 'files' (Idempotency-Key required).");
        group.MapPut("/{id:guid}/photos/order", ReorderPhotosAsync).WithSummary("Set the photo order. The ids must be exactly the draft's photos.");
        group.MapDelete("/{id:guid}/photos/{photoId:guid}", RemovePhotoAsync).WithSummary("Remove a photo from the draft.");
        group.MapGet("/{id:guid}/photos/{photoId:guid}/content", GetPhotoAsync)
            .WithSummary("The photo, shown in place, or as an ordered-name download with download=true.");
        group.MapGet("/{id:guid}/photos.zip", GetZipAsync).RequireRateLimiting(RateLimitingOptions.CostlyPolicyName)
            .WithSummary("Every photo in order, stored uncompressed and streamed.");
        return routes;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context, SocialDraftService service, string? status = null, int? page = null, int? pageSize = null)
    {
        if (!SocialDraftFilterParser.TryParse(status, out SocialDraftFilter filter))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The status filter must be all, needs-action or done."), context);
        }

        PageRequest paging = CatalogQueryBinder.BuildPageRequest(page, pageSize, sort: null, desc: false);
        Result<Page<SocialDraftSummary>> result = await service
            .ListAsync(filter, paging, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return result.IsFailure
            ? CatalogResults.Problem(result.Error, context)
            : Results.Ok(CatalogContractMapper.ToPagedResponse(result.Value, SocialDraftContractMapper.ToResponse));
    }

    private static async Task<IResult> PreviewAsync(
        HttpContext context, SocialDraftService service, string? sourceType, Guid sourceId, string? template, Guid? variantId = null)
    {
        Result<CreateSocialDraftRequest> request = SocialDraftContractMapper.ToRequest(sourceType, sourceId, variantId, template);
        if (request.IsFailure)
        {
            return CatalogResults.Problem(request.Error, context);
        }

        Result<SocialDraftPreview> preview = await service.PreviewAsync(request.Value, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return preview.IsFailure
            ? CatalogResults.Problem(preview.Error, context)
            : Results.Ok(SocialDraftContractMapper.ToResponse(preview.Value));
    }

    private static async Task<IResult> CreateAsync(
        HttpContext context, IAntiforgery antiforgery, SocialDraftService service, CreateSocialDraftContract body)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!MutationHeaders.TryGetIdempotencyKey(context, out string? key))
        {
            return MissingHeader(context, "The Idempotency-Key header is required.");
        }

        Result<CreateSocialDraftRequest> request = SocialDraftContractMapper.ToRequest(body.SourceType, body.SourceId, body.VariantId, body.Template);
        if (request.IsFailure)
        {
            return CatalogResults.Problem(request.Error, context);
        }

        Result<Guid> created = await service.CreateAsync(request.Value, key, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return created.IsFailure
            ? CatalogResults.Problem(created.Error, context)
            : Results.Created($"{RoutePrefix}/{created.Value}", new SocialDraftCreatedResponse { Id = created.Value });
    }

    private static async Task<IResult> GetAsync(HttpContext context, SocialDraftService service, Guid id)
    {
        Result<SocialDraftDetails> details = await service.GetAsync(id, Actor(context), context.RequestAborted).ConfigureAwait(false);
        if (details.IsFailure)
        {
            return CatalogResults.Problem(details.Error, context);
        }

        SocialDraftResponse response = SocialDraftContractMapper.ToResponse(details.Value);

        // The response's token is already a quoted strong ETag (ETag.Encode), so it is the header value as is.
        context.Response.Headers.ETag = response.ETag;
        return Results.Ok(response);
    }

    private static async Task<IResult> GetWarningsAsync(HttpContext context, SocialDraftService service, Guid id)
    {
        Result<IReadOnlyList<SocialDraftWarning>> warnings = await service
            .GetWarningsAsync(id, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return warnings.IsFailure
            ? CatalogResults.Problem(warnings.Error, context)
            : Results.Ok(SocialDraftContractMapper.ToResponse(warnings.Value));
    }

    private static async Task<IResult> UpdateAsync(
        HttpContext context, IAntiforgery antiforgery, SocialDraftService service, Guid id, UpdateSocialDraftContract body)
    {
        IResult? precondition = await CheckMutationAsync(context, antiforgery).ConfigureAwait(false);
        if (precondition is not null)
        {
            return precondition;
        }

        MutationHeaders.TryGetIfMatch(context, out string? eTag);
        Result<string> saved = await service.UpdateAsync(
            id,
            new UpdateSocialDraftRequest(body.FacebookCaption, body.InstagramCaption, body.TargetDate),
            eTag,
            Actor(context),
            context.RequestAborted).ConfigureAwait(false);
        return NoContentWithETag(context, saved);
    }

    private static async Task<IResult> RefreshAsync(HttpContext context, IAntiforgery antiforgery, SocialDraftService service, Guid id)
    {
        IResult? precondition = await CheckMutationAsync(context, antiforgery).ConfigureAwait(false);
        if (precondition is not null)
        {
            return precondition;
        }

        MutationHeaders.TryGetIfMatch(context, out string? eTag);
        Result<string> saved = await service.RefreshAsync(id, eTag, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return NoContentWithETag(context, saved);
    }

    private static async Task<IResult> SetStatusAsync(
        HttpContext context, IAntiforgery antiforgery, SocialDraftService service, Guid id, string channel, SetSocialChannelStatusContract body)
    {
        IResult? precondition = await CheckMutationAsync(context, antiforgery).ConfigureAwait(false);
        if (precondition is not null)
        {
            return precondition;
        }

        if (!SocialDraftContractMapper.TryParseChannel(channel, out SocialChannel parsedChannel))
        {
            return CatalogResults.NotFound(context, "The channel must be facebook or instagram.");
        }

        if (!SocialDraftContractMapper.TryParseStatus(body.Status, out SocialChannelStatus status))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The status must be Draft, Scheduled or Published."), context);
        }

        MutationHeaders.TryGetIfMatch(context, out string? eTag);
        Result<string> saved = await service.SetChannelStatusAsync(
            id, parsedChannel, status, body.PostUrl, eTag, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return NoContentWithETag(context, saved);
    }

    private static async Task<IResult> ListLibraryPhotosAsync(HttpContext context, SocialDraftService service, Guid id)
    {
        Result<IReadOnlyList<SocialLibraryPhoto>> photos = await service
            .ListLibraryPhotosAsync(id, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return photos.IsFailure
            ? CatalogResults.Problem(photos.Error, context)
            : Results.Ok(photos.Value.Select(SocialDraftContractMapper.ToResponse).ToList());
    }

    private static async Task<IResult> AddLibraryPhotoAsync(
        HttpContext context, IAntiforgery antiforgery, SocialDraftService service, Guid id, AddLibraryPhotoContract body)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        Result<Guid> added = await service.AddLibraryPhotoAsync(id, body.MediaAssetId, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return added.IsFailure
            ? CatalogResults.Problem(added.Error, context)
            : Results.Ok(new SocialPhotoAddedResponse { PhotoId = added.Value });
    }

    private static async Task<IResult> UploadPhotosAsync(HttpContext context, IAntiforgery antiforgery, SocialDraftService service, Guid id)
    {
        // Checked before the body is read, so a request without a valid token is refused before any file is buffered.
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!MutationHeaders.TryGetIdempotencyKey(context, out string? key))
        {
            return MissingHeader(context, "The Idempotency-Key header is required.");
        }

        if (!context.Request.HasFormContentType)
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "Send the photos as multipart form data in the 'files' field."), context);
        }

        IFormCollection form;
        try
        {
            form = await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidDataException or BadHttpRequestException)
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.UploadRejected, "The upload was too large or could not be read."), context);
        }

        IReadOnlyList<IFormFile> files = form.Files.GetFiles(UploadFieldName);
        var streams = new List<Stream>(files.Count);
        try
        {
            var uploads = new List<MediaUpload>(files.Count);
            foreach (IFormFile file in files)
            {
                Stream stream = file.OpenReadStream();
                streams.Add(stream);
                uploads.Add(new MediaUpload(file.ContentType ?? string.Empty, file.Length, stream, file.FileName));
            }

            Result<IReadOnlyList<Guid>> added = await service
                .UploadPhotosAsync(id, uploads, key, Actor(context), context.RequestAborted).ConfigureAwait(false);
            return added.IsFailure
                ? CatalogResults.Problem(added.Error, context)
                : Results.Ok(new SocialPhotosUploadedResponse { PhotoIds = added.Value });
        }
        finally
        {
            foreach (Stream stream in streams)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task<IResult> ReorderPhotosAsync(
        HttpContext context, IAntiforgery antiforgery, SocialDraftService service, Guid id, ReorderSocialPhotosContract body)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        Result result = await service.ReorderPhotosAsync(id, body.PhotoIds, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return result.IsFailure
            ? CatalogResults.Problem(SocialDraftContractMapper.ForReorderFailure(result.Error), context)
            : Results.NoContent();
    }

    private static async Task<IResult> RemovePhotoAsync(
        HttpContext context, IAntiforgery antiforgery, SocialDraftService service, Guid id, Guid photoId)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        Result result = await service.RemovePhotoAsync(id, photoId, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
    }

    private static async Task<IResult> GetPhotoAsync(
        HttpContext context, SocialDraftService service, Guid id, Guid photoId, bool download = false)
    {
        Result<SocialPhotoFile> opened = await service.OpenPhotoAsync(id, photoId, Actor(context), context.RequestAborted).ConfigureAwait(false);
        if (opened.IsFailure)
        {
            return CatalogResults.Problem(opened.Error, context);
        }

        SocialPhotoFile file = opened.Value;
        SocialPhotoResponseHeaders.Apply(context.Response, file.FileName, asAttachment: download);

        // Results.Stream disposes the stream, which the file owns, once the response is written.
        return Results.Stream(file.Content.Stream, file.Content.ContentType);
    }

    private static async Task<IResult> GetZipAsync(HttpContext context, SocialDraftService service, Guid id)
    {
        Result<IReadOnlyList<SocialPhotoFile>> opened = await service.OpenAllPhotosAsync(id, Actor(context), context.RequestAborted).ConfigureAwait(false);
        return opened.IsFailure
            ? CatalogResults.Problem(opened.Error, context)
            : new SocialPhotoZipResult(opened.Value, ZipFileName);
    }

    private static ActorContext Actor(HttpContext context) => ActorContextResolver.Resolve(context.User);

    // Validates the CSRF token and requires If-Match, like every other edit. A missing If-Match is a validation error
    // rather than a stale version, so the caller knows to send it.
    private static async Task<IResult?> CheckMutationAsync(HttpContext context, IAntiforgery antiforgery)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        return MutationHeaders.TryGetIfMatch(context, out _) ? null : MissingHeader(context, "The If-Match header is required.");
    }

    private static IResult NoContentWithETag(HttpContext context, Result<string> saved)
    {
        if (saved.IsFailure)
        {
            return CatalogResults.Problem(saved.Error, context);
        }

        context.Response.Headers.ETag = saved.Value;
        return Results.NoContent();
    }

    private static IResult MissingHeader(HttpContext context, string message) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, message), context);
}
