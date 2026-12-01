namespace UnitTests.CatalogImport.Generators;

/// <summary>A generated Shopify export together with the model it was rendered from.</summary>
/// <param name="Products">The product definitions, in file order.</param>
/// <param name="Text">The CSV text.</param>
/// <param name="Sentinels">The values written to non-retained columns; none may reach any import output.</param>
public sealed record ShopifyFileCase(
    IReadOnlyList<ProductDefinition> Products,
    string Text,
    IReadOnlyList<string> Sentinels);
