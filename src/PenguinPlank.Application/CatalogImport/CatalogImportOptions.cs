using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Typed, validated settings for the catalog CSV import, bound from the <c>CatalogImport</c>
/// configuration section. Every value must be positive.
/// </summary>
public sealed class CatalogImportOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "CatalogImport";

    /// <summary>Gets or sets the largest accepted file size in bytes.</summary>
    public int MaxFileBytes { get; set; } = CsvLimits.DefaultMaxFileBytes;

    /// <summary>Gets or sets the largest accepted number of data records.</summary>
    public int MaxRecords { get; set; } = CsvLimits.DefaultMaxRecords;

    /// <summary>Gets or sets the largest accepted number of header columns.</summary>
    public int MaxColumns { get; set; } = CsvLimits.DefaultMaxColumns;

    /// <summary>Gets or sets the largest accepted field length in characters.</summary>
    public int MaxFieldLength { get; set; } = CsvLimits.DefaultMaxFieldLength;

    /// <summary>Gets or sets how many hours a preview is retained before it expires.</summary>
    public int PreviewRetentionHours { get; set; } = 24;

    /// <summary>Gets or sets the interval in minutes between purges of expired previews.</summary>
    public int PurgeIntervalMinutes { get; set; } = 15;

    /// <summary>Gets or sets the number of expired previews purged per batch.</summary>
    public int PurgeBatchSize { get; set; } = 50;

    /// <summary>
    /// Checks that every value is positive.
    /// </summary>
    /// <returns><see langword="true"/> when the options are usable.</returns>
    public bool IsValid()
    {
        return MaxFileBytes > 0
            && MaxRecords > 0
            && MaxColumns > 0
            && MaxFieldLength > 0
            && PreviewRetentionHours > 0
            && PurgeIntervalMinutes > 0
            && PurgeBatchSize > 0;
    }

    /// <summary>
    /// Maps the file-level settings to the limits consumed by the pure CSV parser.
    /// </summary>
    /// <returns>The CSV limits.</returns>
    /// <exception cref="InvalidOperationException">The options are not valid.</exception>
    public CsvLimits ToCsvLimits()
    {
        if (!IsValid())
        {
            throw new InvalidOperationException("CatalogImport options require positive values.");
        }

        return new CsvLimits(MaxFileBytes, MaxRecords, MaxColumns, MaxFieldLength);
    }
}
