namespace PenguinPlank.Application.CatalogImport;

/// <summary>The inputs of one preview upload, already read from the HTTP request by the API boundary.</summary>
/// <param name="ConnectionId">The Shopify integration connection the import is linked to.</param>
/// <param name="UnitOfMeasure">The unit of measure for every variant the import would create.</param>
/// <param name="IncludeArchived">Whether archived Shopify products are imported.</param>
/// <param name="FileName">The client-supplied file name; it is sanitized before use.</param>
/// <param name="FileContent">The uploaded bytes.</param>
/// <param name="IdempotencyKey">The caller's idempotency key; required.</param>
public sealed record CreateImportPreviewRequest(
    Guid ConnectionId,
    string? UnitOfMeasure,
    bool IncludeArchived,
    string? FileName,
    ReadOnlyMemory<byte> FileContent,
    string? IdempotencyKey);
