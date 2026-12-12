namespace PenguinPlank.Web.Catalog;

/// <summary>The Shopify count of one variant as shown in a Variants page row.</summary>
/// <param name="Count">The count text: a number, or <see cref="ShopifyStockText.Unknown"/>.</param>
/// <param name="Note">A short line shown under the count, or <see langword="null"/> when there is none.</param>
/// <param name="Muted">Whether the count is shown in muted text.</param>
public sealed record VariantStockView(string Count, string? Note, bool Muted);
