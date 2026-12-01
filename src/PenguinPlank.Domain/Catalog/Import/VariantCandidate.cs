namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>A variant built from one Shopify record that carries a Variant SKU.</summary>
/// <param name="RecordNumber">The Record_Number of the source record.</param>
/// <param name="LineNumber">The Line_Number of the source record.</param>
/// <param name="Sku">The trimmed SKU with one leading apostrophe removed.</param>
/// <param name="Barcode">The trimmed barcode text with one leading apostrophe removed, or absent.</param>
/// <param name="RetailPrice">The parsed retail price, or absent when the cell is blank or invalid.</param>
/// <param name="OptionValues">The trimmed Option1 to Option3 values; an absent value is an empty string.</param>
/// <param name="VariantName">The derived Variant_Name, or absent.</param>
/// <param name="ExternalKey">The derived variant External_Key. Its length is checked by the planner.</param>
/// <param name="Messages">
/// Every message of the source record, including product-level messages that apply to it. A message with
/// <see cref="ImportSeverity.Error"/> marks the row as Error.
/// </param>
public sealed record VariantCandidate(
    int RecordNumber,
    int LineNumber,
    string Sku,
    string? Barcode,
    decimal? RetailPrice,
    IReadOnlyList<string> OptionValues,
    string? VariantName,
    string ExternalKey,
    IReadOnlyList<ImportMessage> Messages)
{
    /// <summary>Gets whether any message of the record is an Error.</summary>
    public bool HasError => Messages.Any(message => message.Severity == ImportSeverity.Error);
}
