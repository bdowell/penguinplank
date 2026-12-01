using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog.Import;

namespace UnitTests.CatalogImport;

public class CatalogImportOptionsTests
{
    [Fact]
    public void IsValid_Defaults_ReturnsTrue()
    {
        Assert.True(new CatalogImportOptions().IsValid());
    }

    [Theory]
    [InlineData(nameof(CatalogImportOptions.MaxFileBytes))]
    [InlineData(nameof(CatalogImportOptions.MaxRecords))]
    [InlineData(nameof(CatalogImportOptions.MaxColumns))]
    [InlineData(nameof(CatalogImportOptions.MaxFieldLength))]
    [InlineData(nameof(CatalogImportOptions.PreviewRetentionHours))]
    [InlineData(nameof(CatalogImportOptions.PurgeIntervalMinutes))]
    [InlineData(nameof(CatalogImportOptions.PurgeBatchSize))]
    public void IsValid_NonPositiveValue_ReturnsFalse(string propertyName)
    {
        CatalogImportOptions options = new();
        typeof(CatalogImportOptions).GetProperty(propertyName)!.SetValue(options, 0);

        Assert.False(options.IsValid());
        Assert.Throws<InvalidOperationException>(() => options.ToCsvLimits());
    }

    [Fact]
    public void ToCsvLimits_Defaults_EqualsCsvLimitsDefault()
    {
        Assert.Equal(CsvLimits.Default, new CatalogImportOptions().ToCsvLimits());
    }

    [Fact]
    public void ToCsvLimits_CustomValues_CopiesFileLimits()
    {
        CatalogImportOptions options = new()
        {
            MaxFileBytes = 1,
            MaxRecords = 2,
            MaxColumns = 3,
            MaxFieldLength = 4,
        };

        Assert.Equal(new CsvLimits(1, 2, 3, 4), options.ToCsvLimits());
    }
}
