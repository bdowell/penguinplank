namespace UnitTests.CatalogImport.Generators;

/// <summary>One variant of a generated product definition, rendered as one Shopify record.</summary>
/// <param name="Sku">The Variant SKU; unique within a generated file.</param>
/// <param name="OptionValue">The Option1 Value; unique within the product.</param>
/// <param name="Price">The Variant Price as invariant text with two decimals.</param>
public sealed record VariantDefinition(string Sku, string OptionValue, string Price);
