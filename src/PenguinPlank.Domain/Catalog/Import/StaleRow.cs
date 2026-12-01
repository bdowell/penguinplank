namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>A selected row whose recomputed plan differs from the previewed plan.</summary>
/// <param name="RecordNumber">The record number.</param>
/// <param name="LineNumber">The line number.</param>
/// <param name="Handle">The Handle, or <see langword="null"/>.</param>
/// <param name="Sku">The SKU, or <see langword="null"/>.</param>
/// <param name="PreviewedOutcome">The outcome the Owner saw, or <see langword="null"/> when the row did not exist.</param>
/// <param name="RecomputedOutcome">The outcome now, or <see langword="null"/> when the row no longer exists.</param>
public sealed record StaleRow(
    int RecordNumber,
    int LineNumber,
    string? Handle,
    string? Sku,
    ImportRowOutcome? PreviewedOutcome,
    ImportRowOutcome? RecomputedOutcome);
