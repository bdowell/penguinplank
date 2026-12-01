namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Locates the committed synthetic Shopify export. The file is a linked content item copied to the
/// test output directory, so it is read relative to the test assembly rather than the repository.
/// </summary>
internal static class SyntheticShopifyFixture
{
    /// <summary>The value held in every populated "Cost per item" cell; leak tests search for it.</summary>
    public const string CostSentinel = "COST-SENTINEL-7731.19";

    /// <summary>The fixture file name.</summary>
    public const string FileName = "shopify-products-synthetic.csv";

    /// <summary>Gets the absolute path of the fixture in the test output directory.</summary>
    public static string FilePath { get; } = Path.Combine(AppContext.BaseDirectory, "Fixtures", "CatalogImport", FileName);

    /// <summary>Reads the fixture bytes exactly as committed.</summary>
    public static byte[] ReadBytes()
    {
        return File.ReadAllBytes(FilePath);
    }
}
