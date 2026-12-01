namespace PenguinPlank.Application.CatalogImport;

/// <summary>An import run to record inside the apply transaction.</summary>
/// <param name="RunId">The identifier the caller generated for the run.</param>
/// <param name="PreviewId">The applied preview.</param>
/// <param name="ConnectionId">The integration connection the preview used.</param>
/// <param name="AppliedByUserId">The Owner who applied the preview.</param>
/// <param name="PreviewCreatedByUserId">The Owner who created the preview.</param>
/// <param name="FileName">The sanitized upload file name.</param>
/// <param name="FileSha256">The lowercase hexadecimal SHA-256 of the uploaded bytes.</param>
/// <param name="IdempotencyKey">The idempotency key of the apply request.</param>
/// <param name="ProductsCreated">The number of products created.</param>
/// <param name="VariantsCreated">The number of variants created.</param>
/// <param name="ProductsUpdated">The number of products updated.</param>
/// <param name="VariantsUpdated">The number of variants updated.</param>
/// <param name="RowsUnchanged">The number of rows with no change.</param>
/// <param name="RowsNotSelected">The number of rows the Owner did not select.</param>
/// <param name="MappingsCreated">The number of entity mappings created.</param>
/// <param name="ExternalRefsCreated">The number of external references created.</param>
/// <param name="AppliedAtUtc">The instant the apply committed.</param>
public sealed record NewImportRun(
    Guid RunId,
    Guid PreviewId,
    Guid ConnectionId,
    Guid AppliedByUserId,
    Guid PreviewCreatedByUserId,
    string FileName,
    string FileSha256,
    string IdempotencyKey,
    int ProductsCreated,
    int VariantsCreated,
    int ProductsUpdated,
    int VariantsUpdated,
    int RowsUnchanged,
    int RowsNotSelected,
    int MappingsCreated,
    int ExternalRefsCreated,
    DateTimeOffset AppliedAtUtc);
