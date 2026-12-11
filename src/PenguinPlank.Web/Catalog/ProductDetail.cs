using PenguinPlank.Web.Operations;

namespace PenguinPlank.Web.Catalog;

/// <summary>The variant summary and wood pills shown for one product on the Products page.</summary>
/// <param name="VariantSummary">The variant count and price text, for example "3 variants · $45–$85".</param>
/// <param name="Wood">The wood pills to show and how many more exist.</param>
public sealed record ProductDetail(string VariantSummary, WoodBadgeSet Wood);
