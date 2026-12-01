using PenguinPlank.Application.CatalogImport;

namespace UnitTests.CatalogImport;

public class ImportFileNameSanitizerTests
{
    [Theory]
    [InlineData(null, "import.csv")]
    [InlineData("", "import.csv")]
    [InlineData("   ", "import.csv")]
    [InlineData("products.csv", "products.csv")]
    [InlineData(@"C:\exports\products.csv", "products.csv")]
    [InlineData("../../etc/products.csv", "products.csv")]
    [InlineData("dir/", "import.csv")]
    [InlineData("pro\tduc\nts.csv", "products.csv")]
    [InlineData("  spaced.csv  ", "spaced.csv")]
    public void Sanitize_Input_ReturnsSafeLeafName(string? input, string expected)
    {
        Assert.Equal(expected, ImportFileNameSanitizer.Sanitize(input));
    }

    [Fact]
    public void Sanitize_OverlongName_TruncatesToMaximumLength()
    {
        string result = ImportFileNameSanitizer.Sanitize(new string('a', ImportFileNameSanitizer.MaxLength + 40));

        Assert.Equal(ImportFileNameSanitizer.MaxLength, result.Length);
    }

    [Fact]
    public void Sanitize_TruncationSplitsSurrogatePair_DropsTheHighSurrogate()
    {
        string name = new string('a', ImportFileNameSanitizer.MaxLength - 1) + "\U0001F600";

        string result = ImportFileNameSanitizer.Sanitize(name);

        Assert.Equal(ImportFileNameSanitizer.MaxLength - 1, result.Length);
    }
}
