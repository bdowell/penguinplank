using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// The header of a stored preview, without the bulky content and plan blobs. It remains readable after the
/// preview expires or is applied.
/// </summary>
/// <param name="PreviewId">The preview identifier.</param>
/// <param name="ConnectionId">The integration connection the preview uses.</param>
/// <param name="Platform">The connection platform.</param>
/// <param name="Account">The connection account.</param>
/// <param name="CreatedByUserId">The Owner who uploaded the file.</param>
/// <param name="FileName">The sanitized upload file name.</param>
/// <param name="FileSha256">The lowercase hexadecimal SHA-256 of the uploaded bytes.</param>
/// <param name="FileSizeBytes">The size of the uploaded file in bytes.</param>
/// <param name="RecordCount">The number of data records in the file.</param>
/// <param name="ColumnCount">The number of header columns in the file.</param>
/// <param name="UnitOfMeasure">The unit of measure applied to created variants.</param>
/// <param name="Decisions">The current Owner decisions.</param>
/// <param name="OutcomeCounts">The row count per outcome, kept after expiry.</param>
/// <param name="Status">The lifecycle state.</param>
/// <param name="CreatedAtUtc">The instant the preview was created.</param>
/// <param name="ExpiresAtUtc">The instant the preview stops being usable.</param>
/// <param name="ETagToken">The opaque concurrency token to echo as <c>If-Match</c> when saving decisions.</param>
public sealed record StoredImportPreview(
    Guid PreviewId,
    Guid ConnectionId,
    string Platform,
    string Account,
    Guid CreatedByUserId,
    string FileName,
    string FileSha256,
    long FileSizeBytes,
    int RecordCount,
    int ColumnCount,
    string UnitOfMeasure,
    ImportDecisions Decisions,
    IReadOnlyDictionary<ImportRowOutcome, int> OutcomeCounts,
    ImportPreviewStatus Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    string ETagToken);
