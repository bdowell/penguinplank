namespace UnitTests.CatalogImport.Generators;

/// <summary>
/// A generated Shopify product: one Handle with one or more variants, rendered as a multi-row definition whose first
/// record carries the product values and whose later records carry only variant values.
/// </summary>
/// <param name="Handle">The Handle; unique within a generated file.</param>
/// <param name="Title">The Title of the first record.</param>
/// <param name="Type">The Type of the first record.</param>
/// <param name="OptionName">The Option1 Name of the first record.</param>
/// <param name="Variants">The variants in record order; at least one.</param>
public sealed record ProductDefinition(
    string Handle,
    string Title,
    string Type,
    string OptionName,
    IReadOnlyList<VariantDefinition> Variants);
