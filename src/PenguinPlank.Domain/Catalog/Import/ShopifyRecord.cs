namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// The retained cells of one Shopify export record. A property is <see langword="null"/> when the file has no such
/// column; an empty cell is an empty string. Columns that are not retained, including "Cost per item", have no member.
/// </summary>
/// <param name="RecordNumber">The 1-based position of the record among data records, excluding the header.</param>
/// <param name="LineNumber">The 1-based physical line on which the record starts.</param>
/// <param name="Handle">The Handle cell.</param>
/// <param name="Title">The Title cell.</param>
/// <param name="BodyHtml">The Body (HTML) cell.</param>
/// <param name="Type">The Type cell.</param>
/// <param name="Status">The Status cell.</param>
/// <param name="OptionNames">The Option1 Name to Option3 Name cells. Always three elements.</param>
/// <param name="OptionValues">The Option1 Value to Option3 Value cells. Always three elements.</param>
/// <param name="VariantSku">The Variant SKU cell.</param>
/// <param name="VariantPrice">The Variant Price cell.</param>
/// <param name="VariantBarcodes">The Variant Barcodes cell.</param>
/// <param name="ImageSrc">The Image Src cell.</param>
/// <param name="Published">The Published cell.</param>
public sealed record ShopifyRecord(
    int RecordNumber,
    int LineNumber,
    string? Handle,
    string? Title,
    string? BodyHtml,
    string? Type,
    string? Status,
    IReadOnlyList<string?> OptionNames,
    IReadOnlyList<string?> OptionValues,
    string? VariantSku,
    string? VariantPrice,
    string? VariantBarcodes,
    string? ImageSrc,
    string? Published);
