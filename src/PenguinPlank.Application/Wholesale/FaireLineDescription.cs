namespace PenguinPlank.Application.Wholesale;

/// <summary>Builds the product description shown for a matched Faire order line: the product name and its wood.</summary>
public static class FaireLineDescription
{
    /// <summary>The text between the product name and the wood.</summary>
    public const string Separator = " — ";

    /// <summary>Builds the description.</summary>
    /// <param name="productName">The matched variant's product name, or <see langword="null"/> when unknown.</param>
    /// <param name="variantWoods">The woods set on the variant, largest proportion first.</param>
    /// <param name="recipeWoods">The woods named in the variant's lumber recipe, used when the variant names none.</param>
    /// <returns>"Product — Wood, Wood", the product name alone when no wood is known, or <see langword="null"/> without a product name.</returns>
    public static string? Build(string? productName, IReadOnlyList<string> variantWoods, IReadOnlyList<string> recipeWoods)
    {
        ArgumentNullException.ThrowIfNull(variantWoods);
        ArgumentNullException.ThrowIfNull(recipeWoods);
        if (string.IsNullOrWhiteSpace(productName))
        {
            return null;
        }

        IReadOnlyList<string> woods = variantWoods.Count > 0 ? variantWoods : recipeWoods;
        string[] names = [.. woods.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];
        return names.Length == 0 ? productName.Trim() : productName.Trim() + Separator + string.Join(", ", names);
    }
}
