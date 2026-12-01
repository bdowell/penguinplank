namespace PenguinPlank.Web.Api;

/// <summary>One input row named by a failure, such as a stale or rejected import apply.</summary>
/// <param name="RecordNumber">The one-based record number in the file.</param>
/// <param name="LineNumber">The one-based line number in the file.</param>
/// <param name="Handle">The Shopify Handle of the row, if any.</param>
/// <param name="Sku">The SKU of the row, if any.</param>
/// <param name="Code">A stable code describing why the row is named.</param>
public sealed record ApiErrorRow(
    int RecordNumber,
    int LineNumber,
    string? Handle,
    string? Sku,
    string? Code);
