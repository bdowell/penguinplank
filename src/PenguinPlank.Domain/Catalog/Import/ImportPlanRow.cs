namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The planned action and diagnostics for one file record.</summary>
/// <param name="RecordNumber">The 1-based record number among data records.</param>
/// <param name="LineNumber">The 1-based physical line on which the record starts.</param>
/// <param name="Handle">The Shopify Handle, or <see langword="null"/> when unavailable.</param>
/// <param name="Sku">The variant SKU, or <see langword="null"/> when unavailable.</param>
/// <param name="Outcome">The planned outcome.</param>
/// <param name="ShopifyType">The Shopify Type of the product, or <see langword="null"/>.</param>
/// <param name="VariantName">The derived variant name, or <see langword="null"/>.</param>
/// <param name="MatchedProductId">The matched product, when any.</param>
/// <param name="MatchedVariantId">The matched variant, when any.</param>
/// <param name="Suggestion">The SKU suggestion, when the row has one.</param>
/// <param name="ProductDisposition">Whether the product is created, reused, or not applicable.</param>
/// <param name="ProductDiffs">Product field differences; present only on the first record of a Handle.</param>
/// <param name="VariantDiffs">Variant field differences.</param>
/// <param name="ProductKey">The namespaced external key of the product.</param>
/// <param name="VariantKey">The namespaced external key of the variant, or <see langword="null"/>.</param>
/// <param name="NeedsExternalRef">Whether an external reference must be added for the matched record.</param>
/// <param name="Messages">The row messages.</param>
/// <param name="NeedsProductMapping">Whether no mapping exists yet for the product key, so apply creates one for the product. Plans stored before this member existed read as <see langword="false"/>.</param>
public sealed record ImportPlanRow(
    int RecordNumber,
    int LineNumber,
    string? Handle,
    string? Sku,
    ImportRowOutcome Outcome,
    string? ShopifyType,
    string? VariantName,
    Guid? MatchedProductId,
    Guid? MatchedVariantId,
    SkuSuggestion? Suggestion,
    ProductDisposition ProductDisposition,
    IReadOnlyList<FieldDiff> ProductDiffs,
    IReadOnlyList<FieldDiff> VariantDiffs,
    string ProductKey,
    string? VariantKey,
    bool NeedsExternalRef,
    IReadOnlyList<ImportMessage> Messages,
    bool NeedsProductMapping = false);
