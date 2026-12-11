using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;
using PenguinPlank.Api.Composition;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Production;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// CNC design files and SOPs for production. Staff and owners list, view and download them; only owners upload, replace,
/// rename, archive and assign them to batches. Files are served only through the authorized content endpoint, as
/// downloads unless they are PDF, PNG, JPEG or text, which may be shown in place. SVG is always a download, and text and
/// Markdown are shown as plain text, so no uploaded file can run script in the app.
/// </summary>
public static class ProductionAttachmentEndpoints
{
    /// <summary>The route prefix.</summary>
    public const string RoutePrefix = "/api/v1/production-attachments";

    /// <summary>Maps the endpoints.</summary>
    /// <param name="routes">The route builder.</param>
    /// <returns>The same builder.</returns>
    public static IEndpointRouteBuilder MapProductionAttachmentEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        RouteGroupBuilder group = routes.MapGroup(RoutePrefix).WithTags("Production attachments");
        group.MapGet("/", ListAsync).RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner)
            .WithSummary("List a product's attachments, or a workflow's shared stage SOPs");
        group.MapPost("/", CreateAsync).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly).DisableAntiforgery()
            .RequireRateLimiting(RateLimitingOptions.CostlyPolicyName)
            .WithSummary("Upload a new attachment. The body is the file; kind, title, fileName, productId, variantId and stageId are query values.");
        group.MapPost("/{attachmentId:guid}/versions", AddVersionAsync).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly).DisableAntiforgery()
            .RequireRateLimiting(RateLimitingOptions.CostlyPolicyName)
            .WithSummary("Replace an attachment's file with a new version (If-Match required). Earlier versions are kept.");
        group.MapPut("/{attachmentId:guid}", UpdateAsync).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .WithSummary("Rename, archive or restore an attachment (If-Match required)");
        group.MapGet("/versions/{versionId:guid}/content", DownloadAsync).RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner)
            .WithSummary("Download a version, or view it in place with inline=true when its format allows");

        RouteGroupBuilder batches = routes.MapGroup("/api/v1/production-batches/{batchId:guid}/attachments").WithTags("Production attachments");
        batches.MapGet("/", GetBatchAsync).RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner)
            .WithSummary("List the attachment versions assigned to a batch and the current ones that apply to it");
        batches.MapPut("/{attachmentId:guid}", AssignAsync).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .WithSummary("Assign a version of an attachment to an open batch; the change is recorded with who made it and when");
        batches.MapPost("/assign-current", AssignCurrentAsync).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .WithSummary("Assign the current version of every applicable attachment a batch has none of");
        return routes;
    }

    private static async Task<IResult> ListAsync(HttpContext context, ProductionAttachmentService service, Guid? productId, Guid? workflowId, bool includeArchived = false)
    {
        if (productId is null == workflowId is null)
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "Give a productId or a workflowId."), context);
        }

        IReadOnlyList<AttachmentView> items = await service.ListAsync(productId, workflowId, includeArchived, context.RequestAborted).ConfigureAwait(false);
        return Results.Ok(new AttachmentListResponse(
            [.. items.Select(ToResponse)],
            service.MaximumBytes,
            AttachmentFilePolicy.AllowedExtensions(AttachmentKind.Design),
            AttachmentFilePolicy.AllowedExtensions(AttachmentKind.Sop)));
    }

    private static async Task<IResult> CreateAsync(
        HttpContext context, IAntiforgery antiforgery, ProductionAttachmentService service,
        string? kind, string? title, string? fileName, Guid? productId, Guid? variantId, Guid? stageId)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!Enum.TryParse(kind, ignoreCase: true, out AttachmentKind parsed) || !Enum.IsDefined(parsed))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "Choose Design or Sop."), context);
        }

        (MemoryStream? body, IResult? problem) = await ReadBodyAsync(context, service.MaximumBytes).ConfigureAwait(false);
        if (body is null)
        {
            // ReadBodyAsync returns a body or a problem, never neither.
            return problem!;
        }

        await using (body)
        {
            Result<Guid> created = await service.CreateAsync(
                new AttachmentPlacement(parsed, productId, variantId, stageId), title, new AttachmentUpload(fileName, body, body.Length),
                ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return created.IsFailure ? CatalogResults.Problem(created.Error, context) : Results.Ok(new AttachmentCreatedResponse(created.Value));
        }
    }

    private static async Task<IResult> AddVersionAsync(HttpContext context, IAntiforgery antiforgery, ProductionAttachmentService service, Guid attachmentId, string? fileName)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!MutationHeaders.TryGetIfMatch(context, out string? eTag))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The If-Match header is required."), context);
        }

        (MemoryStream? body, IResult? problem) = await ReadBodyAsync(context, service.MaximumBytes).ConfigureAwait(false);
        if (body is null)
        {
            // ReadBodyAsync returns a body or a problem, never neither.
            return problem!;
        }

        await using (body)
        {
            Result result = await service.AddVersionAsync(attachmentId, eTag, new AttachmentUpload(fileName, body, body.Length),
                ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        }
    }

    private static async Task<IResult> UpdateAsync(HttpContext context, IAntiforgery antiforgery, ProductionAttachmentService service, Guid attachmentId, UpdateAttachmentContract body)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        if (!MutationHeaders.TryGetIfMatch(context, out string? eTag))
        {
            return CatalogResults.Problem(new BusinessError(ErrorCode.Validation, "The If-Match header is required."), context);
        }

        Result result = await service.UpdateAsync(attachmentId, eTag, body?.Title, body?.Archived, ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
        return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
    }

    private static async Task<IResult> DownloadAsync(HttpContext context, ProductionAttachmentService service, Guid versionId, bool inline = false)
    {
        Result<(StoredAttachmentVersion Version, Stream Content)> opened = await service.OpenAsync(versionId, context.RequestAborted).ConfigureAwait(false);
        if (opened.IsFailure)
        {
            return CatalogResults.NotFound(context, opened.Error.Message);
        }

        (StoredAttachmentVersion version, Stream content) = opened.Value;
        bool showInline = inline && version.CanViewInline;
        var disposition = new ContentDispositionHeaderValue(showInline ? "inline" : "attachment");
        disposition.SetHttpFileName(version.FileName);
        context.Response.Headers.ContentDisposition = disposition.ToString();
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers.CacheControl = "private, no-store";

        // Text and images shown in place get a sandbox, so nothing in them can run. A PDF viewer does not work sandboxed.
        if (showInline && !string.Equals(version.ContentType, "application/pdf", StringComparison.Ordinal))
        {
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; sandbox";
        }

        return Results.Stream(content, showInline ? version.ContentType : "application/octet-stream");
    }

    private static async Task<IResult> GetBatchAsync(HttpContext context, ProductionAttachmentService service, Guid batchId)
    {
        Result<BatchAttachmentsView> view = await service.GetBatchAsync(batchId, context.RequestAborted).ConfigureAwait(false);
        return view.IsFailure
            ? CatalogResults.NotFound(context, view.Error.Message)
            : Results.Ok(new BatchAttachmentsResponse(view.Value.BatchId, view.Value.ProductName, view.Value.VariantLabel, view.Value.HasAssignments,
                [.. view.Value.Items.Select(item => new BatchAttachmentResponse(
                    ToResponse(item.Attachment),
                    item.AssignedVersion is null ? null : ToResponse(item.AssignedVersion),
                    item.AssignedAtUtc,
                    item.AssignedByUserId,
                    item.IsExplicit,
                    item.Scope.ToString(),
                    item.HasNewerVersion,
                    item.Applies))]));
    }

    private static async Task<IResult> AssignAsync(HttpContext context, IAntiforgery antiforgery, ProductionAttachmentService service, Guid batchId, Guid attachmentId, AssignBatchAttachmentContract body)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        Result result = await service.AssignAsync(batchId, attachmentId, body?.VersionId, ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
        return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
    }

    private static async Task<IResult> AssignCurrentAsync(HttpContext context, IAntiforgery antiforgery, ProductionAttachmentService service, Guid batchId)
    {
        IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
        if (csrf is not null)
        {
            return csrf;
        }

        Result<int> result = await service.AssignCurrentAsync(batchId, ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
        return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.Ok(new AssignCurrentAttachmentsResponse(result.Value));
    }

    // Reads the file into memory, refusing more than the limit, so the service can check its first bytes before storing it.
    private static async Task<(MemoryStream? Body, IResult? Problem)> ReadBodyAsync(HttpContext context, long maximumBytes)
    {
        string limit = AttachmentFilePolicy.TooLargeMessage(maximumBytes);
        if (context.Request.ContentLength > maximumBytes)
        {
            return (null, CatalogResults.Problem(new BusinessError(ErrorCode.UploadRejected, limit), context));
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = maximumBytes + 1;
        }

        var buffer = new MemoryStream();
        byte[] chunk = new byte[81920];
        int read;
        try
        {
            while ((read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted).ConfigureAwait(false)) != 0)
            {
                if (buffer.Length + read > maximumBytes)
                {
                    await buffer.DisposeAsync().ConfigureAwait(false);
                    return (null, CatalogResults.Problem(new BusinessError(ErrorCode.UploadRejected, limit), context));
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
            }
        }
        catch (BadHttpRequestException)
        {
            await buffer.DisposeAsync().ConfigureAwait(false);
            return (null, CatalogResults.Problem(new BusinessError(ErrorCode.UploadRejected, limit), context));
        }

        buffer.Position = 0;
        return (buffer, null);
    }

    private static AttachmentResponse ToResponse(AttachmentView view) => new(
        view.Id, view.Kind.ToString(), view.Scope.ToString(), view.Title, view.ProductId, view.ProductName, view.VariantId, view.VariantLabel,
        view.WorkflowId, view.WorkflowName, view.StageId, view.StageName, view.IsArchived, view.ETag, [.. view.Versions.Select(ToResponse)]);

    private static AttachmentVersionResponse ToResponse(AttachmentVersionView version) => new(
        version.Id, version.VersionNumber, version.FileName, version.ContentType, version.SizeBytes, version.UploadedAtUtc, version.CanViewInline);
}
