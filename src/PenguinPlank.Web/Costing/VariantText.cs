using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Costing;

/// <summary>Text shown for a catalog variant on the costing screens.</summary>
public static class VariantText
{
    /// <summary>The SKU, followed by the variant name when it has one.</summary>
    /// <param name="variant">The variant.</param>
    public static string Label(VariantResponse variant)
    {
        ArgumentNullException.ThrowIfNull(variant);
        return string.IsNullOrWhiteSpace(variant.Name) ? variant.Sku : $"{variant.Sku} \u2014 {variant.Name}";
    }
}
