using PenguinPlank.Domain.Common;
namespace PenguinPlank.Domain.Production;

/// <summary>What a production attachment holds.</summary>
public enum AttachmentKind
{
    /// <summary>A CNC design file for one workflow stage: shared by the workflow, or for a product, optionally for one variant.</summary>
    Design = 0,

    /// <summary>A standard operating procedure: for a whole product, one stage of a product, or one shared workflow stage.</summary>
    Sop = 1,
}

/// <summary>
/// A titled file used in production, such as "Body cutout" or "Glue-up instructions". Its content lives in immutable
/// <see cref="ProductionAttachmentVersion"/> rows; replacing the file adds a version. An archived attachment is no longer
/// given to new batches but stays readable for the batches that reference it.
/// </summary>
/// <remarks>
/// The scope is one of: a product's stage design (<see cref="ProductId"/> and <see cref="WorkflowStageId"/>, with
/// <see cref="VariantId"/> for a variant override), a product SOP (<see cref="ProductId"/> only), a product stage SOP
/// (<see cref="ProductId"/> and <see cref="WorkflowStageId"/>), or a shared stage design or SOP (<see cref="WorkflowStageId"/> only).
/// <see cref="AttachmentScopePolicy"/> decides which combinations are valid.
/// </remarks>
public class ProductionAttachment : VersionedEntity
{
    /// <summary>Gets or sets whether this is a design file or an SOP.</summary>
    public AttachmentKind Kind { get; set; }

    /// <summary>Gets or sets the descriptive title shown to workers.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the product, or <see langword="null"/> for a shared workflow stage file.</summary>
    public Guid? ProductId { get; set; }

    /// <summary>Gets or sets the variant a design overrides the product's file for, or <see langword="null"/>.</summary>
    public Guid? VariantId { get; set; }

    /// <summary>Gets or sets the workflow of <see cref="WorkflowStageId"/>, kept so shared stage files can be listed per workflow.</summary>
    public Guid? ProductionWorkflowId { get; set; }

    /// <summary>Gets or sets the workflow stage, or <see langword="null"/> for a whole-product SOP.</summary>
    public Guid? WorkflowStageId { get; set; }

    /// <summary>Gets or sets when the attachment was archived, or <see langword="null"/> while it is current.</summary>
    public DateTimeOffset? ArchivedAtUtc { get; set; }

    /// <summary>Gets or sets who archived it.</summary>
    public Guid? ArchivedByUserId { get; set; }
}

/// <summary>One immutable uploaded file of an attachment. <see cref="Entity.CreatedAtUtc"/> is the upload time.</summary>
public class ProductionAttachmentVersion : Entity
{
    /// <summary>Gets or sets the attachment.</summary>
    public Guid ProductionAttachmentId { get; set; }

    /// <summary>Gets or sets the version number, starting at 1.</summary>
    public int VersionNumber { get; set; }

    /// <summary>Gets or sets the uploaded file name, without any path.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Gets or sets the content type the file is served with, decided from its extension.</summary>
    public string ContentType { get; set; } = string.Empty;

    /// <summary>Gets or sets the file size in bytes.</summary>
    public long SizeBytes { get; set; }

    /// <summary>Gets or sets the SHA-256 checksum of the content, as lower-case hex.</summary>
    public string Checksum { get; set; } = string.Empty;

    /// <summary>Gets or sets the randomized file store key.</summary>
    public string StorageKey { get; set; } = string.Empty;

    /// <summary>Gets or sets who uploaded it.</summary>
    public Guid? UploadedByUserId { get; set; }
}

/// <summary>
/// The attachment version a batch was given. A change to a newer version adds a row and marks the previous one replaced,
/// so who assigned each version and when is kept. <see cref="Entity.CreatedAtUtc"/> is the assignment time.
/// </summary>
public class BatchAttachmentAssignment : Entity
{
    /// <summary>Gets or sets the batch.</summary>
    public Guid ProductionBatchId { get; set; }

    /// <summary>Gets or sets the attachment.</summary>
    public Guid ProductionAttachmentId { get; set; }

    /// <summary>Gets or sets the assigned version.</summary>
    public Guid ProductionAttachmentVersionId { get; set; }

    /// <summary>Gets or sets who assigned it, or <see langword="null"/> when it was given when the batch was created by the system.</summary>
    public Guid? AssignedByUserId { get; set; }

    /// <summary>Gets or sets whether the assignment was made explicitly by an owner, rather than when the batch was created.</summary>
    public bool IsExplicit { get; set; }

    /// <summary>Gets or sets when a newer assignment replaced this one, or <see langword="null"/> while it is the batch's version.</summary>
    public DateTimeOffset? ReplacedAtUtc { get; set; }
}
