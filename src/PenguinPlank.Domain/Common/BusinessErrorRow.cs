namespace PenguinPlank.Domain.Common;

/// <summary>
/// One input row named by a <see cref="BusinessError"/>, for failures that concern specific rows of an
/// uploaded file.
/// </summary>
/// <param name="RecordNumber">The one-based data record number.</param>
/// <param name="LineNumber">The one-based line number in the file.</param>
/// <param name="Handle">The product handle of the row, if any.</param>
/// <param name="Sku">The SKU of the row, if any.</param>
/// <param name="Code">A stable code describing why the row is named.</param>
public sealed record BusinessErrorRow(
    int RecordNumber,
    int LineNumber,
    string? Handle,
    string? Sku,
    string Code);
