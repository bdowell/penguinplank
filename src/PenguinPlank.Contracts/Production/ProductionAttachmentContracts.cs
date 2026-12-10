namespace PenguinPlank.Contracts.Production;

/// <summary>One uploaded file of an attachment. <c>CanViewInline</c> is true for PDF, PNG, JPEG and text.</summary>
public sealed record AttachmentVersionResponse(Guid VersionId, int VersionNumber, string FileName, string ContentType, long SizeBytes, DateTimeOffset UploadedAtUtc, bool CanViewInline);

/// <summary>
/// A production attachment. <c>Kind</c> is Design or Sop. <c>Scope</c> is VariantStage, ProductStage, Product or SharedStage.
/// <c>Versions</c> are newest first.
/// </summary>
public sealed record AttachmentResponse(
    Guid AttachmentId,
    string Kind,
    string Scope,
    string Title,
    Guid? ProductId,
    string? ProductName,
    Guid? VariantId,
    string? VariantLabel,
    Guid? WorkflowId,
    string? WorkflowName,
    Guid? StageId,
    string? StageName,
    bool IsArchived,
    string ETag,
    IReadOnlyList<AttachmentVersionResponse> Versions);

/// <summary>Attachments, with the upload limit and the accepted extensions.</summary>
public sealed record AttachmentListResponse(IReadOnlyList<AttachmentResponse> Items, long MaxUploadBytes, IReadOnlyList<string> DesignExtensions, IReadOnlyList<string> SopExtensions);

/// <summary>The attachment an upload created.</summary>
public sealed record AttachmentCreatedResponse(Guid AttachmentId);

/// <summary>A rename, archive or restore. A null field is left unchanged.</summary>
public sealed record UpdateAttachmentContract(string? Title, bool? Archived);

/// <summary>
/// An attachment of a batch. <c>AssignedVersion</c> is the version the batch uses, or null when none is assigned.
/// <c>IsExplicit</c> is true when an owner assigned it, false when it was given at batch creation. <c>Applies</c> is false
/// when the batch keeps an assigned file that new batches no longer get, for example a shared design after a product
/// override was added, or an archived file.
/// </summary>
public sealed record BatchAttachmentResponse(
    AttachmentResponse Attachment,
    AttachmentVersionResponse? AssignedVersion,
    DateTimeOffset? AssignedAtUtc,
    Guid? AssignedByUserId,
    bool IsExplicit,
    string Scope,
    bool HasNewerVersion,
    bool Applies = true);

/// <summary>A batch's attachments.</summary>
public sealed record BatchAttachmentsResponse(Guid BatchId, string ProductName, string VariantLabel, bool HasAssignments, IReadOnlyList<BatchAttachmentResponse> Items);

/// <summary>The version to give a batch; null gives the newest.</summary>
public sealed record AssignBatchAttachmentContract(Guid? VersionId);

/// <summary>How many attachments were assigned.</summary>
public sealed record AssignCurrentAttachmentsResponse(int Assigned);
