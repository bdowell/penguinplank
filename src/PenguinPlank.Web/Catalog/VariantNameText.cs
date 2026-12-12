using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>Words a variant's name for the Variants page (requirement 2.1).</summary>
public static class VariantNameText
{
    /// <summary>Shown, in muted text by the caller, for a variant without a name.</summary>
    public const string DefaultName = "Default";

    /// <summary>Returns the variant's trimmed name, or <see cref="DefaultName"/> when it is blank.</summary>
    /// <param name="variant">The variant.</param>
    /// <returns>The name text.</returns>
    public static string For(VariantResponse variant)
    {
        ArgumentNullException.ThrowIfNull(variant);
        return string.IsNullOrWhiteSpace(variant.Name) ? DefaultName : variant.Name.Trim();
    }
}
