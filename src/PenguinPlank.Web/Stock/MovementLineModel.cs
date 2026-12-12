namespace PenguinPlank.Web.Stock;

/// <summary>One movement line as the Movements view shows it (requirement 4.2).</summary>
/// <param name="IsKnownVariant">Whether the line's variant is among the variants the page read.</param>
/// <param name="ProductName">The product name, the SKU when the product is not known, or the variant label when the variant is not known.</param>
/// <param name="VariantName">The variant name or "Default"; empty when the variant is not known.</param>
/// <param name="Sku">The SKU; empty when the variant is not known.</param>
/// <param name="SignedQuantity">The quantity signed relative to the workshop.</param>
/// <param name="QuantityText">The signed quantity, for example "+3" or "−2" (with a U+2212 minus sign).</param>
/// <param name="AccessibleText">The direction in words, for example "added 3" or "removed 2".</param>
/// <param name="ToneClass">The text colour class for the quantity.</param>
public sealed record MovementLineModel(
    bool IsKnownVariant,
    string ProductName,
    string VariantName,
    string Sku,
    int SignedQuantity,
    string QuantityText,
    string AccessibleText,
    string ToneClass);
