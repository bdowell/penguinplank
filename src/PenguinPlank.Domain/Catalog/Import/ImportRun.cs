using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// The record of one successful apply of a catalog import preview: both actors, the file
/// identity, the idempotency key, and the counts of what changed.
/// </summary>
/// <remarks>
/// A preview has at most one run, enforced by a unique index on <see cref="PreviewId"/>
/// (requirements 8.11 and 9.6). A failed apply rolls back and writes no run. The run copies the
/// file name and hash so it outlives the preview content. It is written once, so it derives from
/// <see cref="Entity"/>.
/// </remarks>
public class ImportRun : Entity
{
    /// <summary>The applied preview.</summary>
    public Guid PreviewId { get; set; }

    /// <summary>The integration connection the preview used.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>The Owner who applied the preview.</summary>
    public Guid AppliedByUserId { get; set; }

    /// <summary>The Owner who created the preview.</summary>
    public Guid PreviewCreatedByUserId { get; set; }

    /// <summary>The sanitized upload file name, copied from the preview.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>The lowercase hexadecimal SHA-256 of the uploaded bytes, copied from the preview.</summary>
    public string FileSha256 { get; set; } = string.Empty;

    /// <summary>The idempotency key of the apply request.</summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>The number of products created.</summary>
    public int ProductsCreated { get; set; }

    /// <summary>The number of variants created.</summary>
    public int VariantsCreated { get; set; }

    /// <summary>The number of products updated.</summary>
    public int ProductsUpdated { get; set; }

    /// <summary>The number of variants updated.</summary>
    public int VariantsUpdated { get; set; }

    /// <summary>The number of rows with no change.</summary>
    public int RowsUnchanged { get; set; }

    /// <summary>The number of rows the Owner did not select.</summary>
    public int RowsNotSelected { get; set; }

    /// <summary>The number of entity mappings created.</summary>
    public int MappingsCreated { get; set; }

    /// <summary>The number of external references created.</summary>
    public int ExternalRefsCreated { get; set; }

    /// <summary>The instant the apply committed.</summary>
    public DateTimeOffset AppliedAtUtc { get; set; }
}
