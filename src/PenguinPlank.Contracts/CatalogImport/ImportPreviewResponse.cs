namespace PenguinPlank.Contracts.CatalogImport;

/// <summary>
/// The stored preview summary returned on create, read, and decision update (requirements 7.2, 7.3, 7.8).
/// </summary>
/// <remarks>
/// A standalone Contracts DTO with no persistence entity or server dependency. Count maps are keyed
/// by stable outcome or severity strings. The opaque <see cref="ETag"/> is echoed as <c>If-Match</c>
/// on a decision update.
/// </remarks>
public sealed record ImportPreviewResponse
{
    /// <summary>The fixed statement that stock quantities cannot be imported from this file.</summary>
    public const string StockNotImportedStatement = "Stock quantities cannot be imported from this file.";

    /// <summary>The preview identifier.</summary>
    public required Guid PreviewId { get; init; }

    /// <summary>The uploaded file name.</summary>
    public required string FileName { get; init; }

    /// <summary>The lowercase hexadecimal SHA-256 hash of the uploaded bytes.</summary>
    public required string FileSha256 { get; init; }

    /// <summary>When the preview was created (UTC).</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>When the preview expires (UTC).</summary>
    public required DateTimeOffset ExpiresAtUtc { get; init; }

    /// <summary>The Shopify connection the preview was planned against.</summary>
    public required Guid ConnectionId { get; init; }

    /// <summary>The unit of measure given to new variants.</summary>
    public required string UnitOfMeasure { get; init; }

    /// <summary>Whether archived Shopify products are included.</summary>
    public required bool IncludeArchived { get; init; }

    /// <summary>Row counts keyed by outcome string ("Create", "Update", "Unchanged", "Skipped", "Error").</summary>
    public required IReadOnlyDictionary<string, int> OutcomeCounts { get; init; }

    /// <summary>Message counts keyed by severity string ("Info", "Warning", "Error").</summary>
    public required IReadOnlyDictionary<string, int> SeverityCounts { get; init; }

    /// <summary>The number of archived Handles skipped.</summary>
    public required int SkippedArchivedHandleCount { get; init; }

    /// <summary>The number of archived records skipped.</summary>
    public required int SkippedArchivedRecordCount { get; init; }

    /// <summary>The number of image-only records skipped.</summary>
    public required int ImageOnlyRecordCount { get; init; }

    /// <summary>The per-type tracking table.</summary>
    public IReadOnlyList<TypeTrackingRowResponse> TypeTracking { get; init; } = [];

    /// <summary>The names of columns in the file that are not imported.</summary>
    public IReadOnlyList<string> NotImportedColumns { get; init; } = [];

    /// <summary>States that stock quantities cannot be imported; see <see cref="StockNotImportedStatement"/>.</summary>
    public string StockNotImported { get; init; } = StockNotImportedStatement;

    /// <summary>The current decisions.</summary>
    public required ImportDecisionsContract Decisions { get; init; }

    /// <summary>The number of rows currently selected for apply that are Creates.</summary>
    public required int SelectedCreateCount { get; init; }

    /// <summary>The number of rows currently selected for apply that are Updates.</summary>
    public required int SelectedUpdateCount { get; init; }

    /// <summary>The number of products an apply would create under the current decisions.</summary>
    public int ProductsToCreateCount { get; init; }

    /// <summary>The number of variants an apply would create under the current decisions.</summary>
    public int VariantsToCreateCount { get; init; }

    /// <summary>The number of products an apply would update under the current decisions.</summary>
    public int ProductsToUpdateCount { get; init; }

    /// <summary>The number of variants an apply would update under the current decisions.</summary>
    public int VariantsToUpdateCount { get; init; }

    /// <summary>The number of product and variant mappings an apply would create under the current decisions.</summary>
    public int MappingsToCreateCount { get; init; }

    /// <summary>When a file with the same hash was previously applied (UTC), or <see langword="null"/>.</summary>
    public DateTimeOffset? AlreadyAppliedOn { get; init; }

    /// <summary>The opaque concurrency token to echo as <c>If-Match</c> on a decision update.</summary>
    public required string ETag { get; init; }
}
