using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>A preview to store: the header values, the retained content, and the computed plan.</summary>
/// <param name="PreviewId">The identifier the caller generated for the preview.</param>
/// <param name="ConnectionId">The integration connection the preview uses.</param>
/// <param name="Platform">The connection platform, copied so the plan is reproducible.</param>
/// <param name="Account">The connection account, copied so the plan is reproducible.</param>
/// <param name="CreatedByUserId">The Owner who uploaded the file.</param>
/// <param name="FileName">The sanitized upload file name.</param>
/// <param name="FileSha256">The lowercase hexadecimal SHA-256 of the uploaded bytes.</param>
/// <param name="FileSizeBytes">The size of the uploaded file in bytes.</param>
/// <param name="RecordCount">The number of data records in the file.</param>
/// <param name="ColumnCount">The number of header columns in the file.</param>
/// <param name="UnitOfMeasure">The unit of measure applied to created variants.</param>
/// <param name="Decisions">The initial Owner decisions.</param>
/// <param name="CreatedAtUtc">The instant the preview was created.</param>
/// <param name="ExpiresAtUtc">The instant the preview stops being usable.</param>
/// <param name="Content">The retained-column content.</param>
/// <param name="Plan">The computed plan.</param>
public sealed record NewImportPreview(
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
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    ImportContent Content,
    ImportPlan Plan);
