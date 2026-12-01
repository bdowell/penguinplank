namespace PenguinPlank.Application.CatalogImport;

/// <summary>The inputs of an import apply.</summary>
/// <param name="PreviewId">The preview to apply.</param>
/// <param name="IdempotencyKey">The caller's idempotency key. Required.</param>
/// <param name="ExpectedCreateRows">The number of selected Create rows the Owner confirmed.</param>
/// <param name="ExpectedUpdateRows">The number of selected Update rows the Owner confirmed.</param>
public sealed record ApplyImportPreviewRequest(
    Guid PreviewId,
    string IdempotencyKey,
    int ExpectedCreateRows,
    int ExpectedUpdateRows);
