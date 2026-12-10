using System.Globalization;
using PenguinPlank.Contracts.Production;
namespace PenguinPlank.Web.Api;

/// <summary>What a new attachment is and where it applies.</summary>
/// <param name="Kind">"Design" or "Sop".</param>
/// <param name="Title">The title, such as "Body cutout".</param>
/// <param name="FileName">The file name.</param>
/// <param name="ProductId">The product, or <see langword="null"/> for a shared stage SOP.</param>
/// <param name="VariantId">The variant of a design override, or <see langword="null"/>.</param>
/// <param name="StageId">The workflow stage, or <see langword="null"/> for a whole-product SOP.</param>
public sealed record NewAttachment(string Kind, string Title, string FileName, Guid? ProductId, Guid? VariantId, Guid? StageId);

/// <summary>Same-origin boundary for production attachments (CNC designs and SOPs).</summary>
public interface IProductionAttachmentApiClient
{
    /// <summary>Lists a product's attachments.</summary>
    /// <param name="productId">The product.</param>
    /// <param name="includeArchived">Whether to include archived ones.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The attachments, the upload limit and the accepted extensions.</returns>
    Task<ApiResult<AttachmentListResponse>> ListForProductAsync(Guid productId, bool includeArchived, CancellationToken cancellationToken = default);

    /// <summary>Lists a workflow's shared stage SOPs.</summary>
    /// <param name="workflowId">The workflow.</param>
    /// <param name="includeArchived">Whether to include archived ones.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The attachments, the upload limit and the accepted extensions.</returns>
    Task<ApiResult<AttachmentListResponse>> ListForWorkflowAsync(Guid workflowId, bool includeArchived, CancellationToken cancellationToken = default);

    /// <summary>Uploads a new attachment.</summary>
    /// <param name="attachment">What it is and where it applies.</param>
    /// <param name="content">The file.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The new attachment, or the error.</returns>
    Task<ApiResult<AttachmentCreatedResponse>> CreateAsync(NewAttachment attachment, byte[] content, CancellationToken cancellationToken = default);

    /// <summary>Replaces an attachment's file with a new version.</summary>
    /// <param name="attachmentId">The attachment.</param>
    /// <param name="fileName">The file name.</param>
    /// <param name="content">The file.</param>
    /// <param name="eTag">The attachment version the owner saw.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or the error.</returns>
    Task<ApiResult> AddVersionAsync(Guid attachmentId, string fileName, byte[] content, string eTag, CancellationToken cancellationToken = default);

    /// <summary>Renames, archives or restores an attachment.</summary>
    /// <param name="attachmentId">The attachment.</param>
    /// <param name="change">The change.</param>
    /// <param name="eTag">The attachment version the owner saw.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or the error.</returns>
    Task<ApiResult> UpdateAsync(Guid attachmentId, UpdateAttachmentContract change, string eTag, CancellationToken cancellationToken = default);

    /// <summary>Reads a batch's attachments.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The attachments, or the error.</returns>
    Task<ApiResult<BatchAttachmentsResponse>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken = default);

    /// <summary>Assigns a version of an attachment to a batch.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="attachmentId">The attachment.</param>
    /// <param name="versionId">The version, or <see langword="null"/> for the newest.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or the error.</returns>
    Task<ApiResult> AssignAsync(Guid batchId, Guid attachmentId, Guid? versionId, CancellationToken cancellationToken = default);

    /// <summary>Assigns the current version of every applicable attachment a batch has none of.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>How many were assigned, or the error.</returns>
    Task<ApiResult<AssignCurrentAttachmentsResponse>> AssignCurrentAsync(Guid batchId, CancellationToken cancellationToken = default);
}

/// <summary>Same-origin production attachment client.</summary>
public sealed class ProductionAttachmentApiClient(ApiRequestSender sender) : IProductionAttachmentApiClient
{
    private const string Root = "api/v1/production-attachments";
    private const string OctetStream = "application/octet-stream";

    /// <summary>Gets the link that downloads a version.</summary>
    /// <param name="versionId">The version.</param>
    /// <returns>The relative link.</returns>
    public static string DownloadHref(Guid versionId) => $"{Root}/versions/{versionId:D}/content";

    /// <summary>Gets the link that shows a version in place.</summary>
    /// <param name="versionId">The version.</param>
    /// <returns>The relative link.</returns>
    public static string ViewHref(Guid versionId) => DownloadHref(versionId) + "?inline=true";

    /// <inheritdoc />
    public Task<ApiResult<AttachmentListResponse>> ListForProductAsync(Guid productId, bool includeArchived, CancellationToken cancellationToken = default) =>
        sender.GetAsync<AttachmentListResponse>($"{Root}?productId={productId:D}&includeArchived={Flag(includeArchived)}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<AttachmentListResponse>> ListForWorkflowAsync(Guid workflowId, bool includeArchived, CancellationToken cancellationToken = default) =>
        sender.GetAsync<AttachmentListResponse>($"{Root}?workflowId={workflowId:D}&includeArchived={Flag(includeArchived)}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<AttachmentCreatedResponse>> CreateAsync(NewAttachment attachment, byte[] content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        var query = new List<string>
        {
            "kind=" + Uri.EscapeDataString(attachment.Kind),
            "title=" + Uri.EscapeDataString(attachment.Title),
            "fileName=" + Uri.EscapeDataString(attachment.FileName),
        };
        AddId(query, "productId", attachment.ProductId);
        AddId(query, "variantId", attachment.VariantId);
        AddId(query, "stageId", attachment.StageId);
        return sender.SendBytesAsync<AttachmentCreatedResponse>(HttpMethod.Post, $"{Root}?{string.Join('&', query)}", content, OctetStream, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> AddVersionAsync(Guid attachmentId, string fileName, byte[] content, string eTag, CancellationToken cancellationToken = default) =>
        sender.SendBytesAsync(HttpMethod.Post, $"{Root}/{attachmentId:D}/versions?fileName={Uri.EscapeDataString(fileName)}", content, OctetStream, eTag, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> UpdateAsync(Guid attachmentId, UpdateAttachmentContract change, string eTag, CancellationToken cancellationToken = default) =>
        sender.SendAsync(HttpMethod.Put, $"{Root}/{attachmentId:D}", change, eTag, null, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<BatchAttachmentsResponse>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken = default) =>
        sender.GetAsync<BatchAttachmentsResponse>($"api/v1/production-batches/{batchId:D}/attachments", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> AssignAsync(Guid batchId, Guid attachmentId, Guid? versionId, CancellationToken cancellationToken = default) =>
        sender.SendAsync(HttpMethod.Put, $"api/v1/production-batches/{batchId:D}/attachments/{attachmentId:D}", new AssignBatchAttachmentContract(versionId), null, null, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<AssignCurrentAttachmentsResponse>> AssignCurrentAsync(Guid batchId, CancellationToken cancellationToken = default) =>
        sender.SendCommandAsync<AssignCurrentAttachmentsResponse>(HttpMethod.Post, $"api/v1/production-batches/{batchId:D}/attachments/assign-current", null, null, cancellationToken);

    private static string Flag(bool value) => value ? "true" : "false";

    private static void AddId(List<string> query, string name, Guid? value)
    {
        if (value is Guid id)
        {
            query.Add(string.Create(CultureInfo.InvariantCulture, $"{name}={id:D}"));
        }
    }
}
