using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// The header of a stored catalog import preview: who uploaded which file for which connection,
/// the Owner's decisions, the outcome counts, and the lifecycle state.
/// </summary>
/// <remarks>
/// <para>
/// The header is kept after the preview expires or is applied, so the file name, hash, and
/// counts remain available (requirements 7.14 and 13.9). The bulky retained records and the
/// computed plan live in <see cref="ImportPreviewContent"/>, which is deleted on expiry or apply.
/// </para>
/// <para>
/// It derives from <see cref="VersionedEntity"/> so decision updates are protected by
/// <c>If-Match</c> on the row version.
/// </para>
/// </remarks>
public class ImportPreview : VersionedEntity
{
    /// <summary>The integration connection whose mapping account the preview uses.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>The connection platform, copied at upload so the plan is reproducible.</summary>
    public string Platform { get; set; } = string.Empty;

    /// <summary>The connection account, copied at upload so the plan is reproducible.</summary>
    public string Account { get; set; } = string.Empty;

    /// <summary>The Owner who created the preview.</summary>
    public Guid CreatedByUserId { get; set; }

    /// <summary>The sanitized upload file name (path stripped, control characters removed).</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>The lowercase hexadecimal SHA-256 of the uploaded bytes.</summary>
    public string FileSha256 { get; set; } = string.Empty;

    /// <summary>The size of the uploaded file in bytes.</summary>
    public long FileSizeBytes { get; set; }

    /// <summary>The number of data records in the file.</summary>
    public int RecordCount { get; set; }

    /// <summary>The number of header columns in the file.</summary>
    public int ColumnCount { get; set; }

    /// <summary>The unit of measure applied to created variants.</summary>
    public string UnitOfMeasure { get; set; } = string.Empty;

    /// <summary>The serialized Owner decisions (archived option, type tracking, suggestions, selection).</summary>
    public string DecisionsJson { get; set; } = string.Empty;

    /// <summary>The serialized outcome counts, kept after expiry.</summary>
    public string OutcomeCountsJson { get; set; } = string.Empty;

    /// <summary>The lifecycle state. Defaults to <see cref="ImportPreviewStatus.Active"/>.</summary>
    public ImportPreviewStatus Status { get; set; } = ImportPreviewStatus.Active;

    /// <summary>The instant the preview stops being usable.</summary>
    public DateTimeOffset ExpiresAtUtc { get; set; }
}
