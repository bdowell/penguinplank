namespace PenguinPlank.Contracts.CatalogImport;

/// <summary>
/// One planned import row in a preview page, returned in file order (requirement 7.7).
/// </summary>
public sealed record ImportPreviewRowResponse
{
    /// <summary>The one-based record number in the file.</summary>
    public required int RecordNumber { get; init; }

    /// <summary>The one-based line number on which the record starts.</summary>
    public required int LineNumber { get; init; }

    /// <summary>The Shopify handle, when present.</summary>
    public string? Handle { get; init; }

    /// <summary>The variant SKU, when present.</summary>
    public string? Sku { get; init; }

    /// <summary>The row outcome as a stable string ("Create", "Update", "Unchanged", "Skipped", or "Error").</summary>
    public required string Outcome { get; init; }

    /// <summary>The Shopify product type, when present.</summary>
    public string? ShopifyType { get; init; }

    /// <summary>The derived variant name, or <see langword="null"/> when empty.</summary>
    public string? VariantName { get; init; }

    /// <summary>The matched internal product, when one exists.</summary>
    public Guid? MatchedProductId { get; init; }

    /// <summary>The matched internal variant, when one exists.</summary>
    public Guid? MatchedVariantId { get; init; }

    /// <summary>The SKU suggestion for this row, when one exists.</summary>
    public SkuSuggestionResponse? Suggestion { get; init; }

    /// <summary>The field differences (product and variant) that an update would apply.</summary>
    public IReadOnlyList<FieldDiffResponse> Differences { get; init; } = [];

    /// <summary>The messages for this row.</summary>
    public IReadOnlyList<ImportMessageResponse> Messages { get; init; } = [];

    /// <summary>Whether the row is currently selected for apply.</summary>
    public required bool IsSelected { get; init; }
}
