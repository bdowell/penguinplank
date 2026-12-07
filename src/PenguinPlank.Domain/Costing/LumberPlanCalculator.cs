namespace PenguinPlank.Domain.Costing;

/// <summary>A strip group in a recipe part, with the price saved on the recipe when there is one.</summary>
/// <param name="Wood">The wood type name, which carries its thickness and grade, for example "Walnut (4/4 FAS)".</param>
/// <param name="Count">The number of strips.</param>
/// <param name="WidthInches">The finished width of each strip, in inches.</param>
/// <param name="RecipePricePerBoardFoot">The price saved on the recipe strip, in USD, or <see langword="null"/>.</param>
public sealed record LumberPlanStrip(string Wood, int Count, decimal WidthInches, decimal? RecipePricePerBoardFoot);

/// <summary>One separately milled part of a product.</summary>
/// <param name="LengthInches">Finished length in inches.</param>
/// <param name="ThicknessInches">Finished thickness in inches.</param>
/// <param name="Quantity">The number of this part in one product.</param>
/// <param name="WastePercent">The purchasing allowance as a percentage of finished volume.</param>
/// <param name="Strips">The strip groups across the part's width.</param>
public sealed record LumberPlanPart(decimal LengthInches, decimal ThicknessInches, int Quantity, decimal WastePercent, IReadOnlyList<LumberPlanStrip> Strips);

/// <summary>A product to make and its recipe parts.</summary>
/// <param name="Quantity">The number of products to make.</param>
/// <param name="Parts">The recipe parts of one product.</param>
public sealed record LumberPlanItem(int Quantity, IReadOnlyList<LumberPlanPart> Parts);

/// <summary>Where a shopping-list price came from.</summary>
public enum LumberPriceSource
{
    /// <summary>No price is known for the wood.</summary>
    Missing = 0,

    /// <summary>The current price on the wood type.</summary>
    WoodType = 1,

    /// <summary>The price saved on the recipe, used when the wood type has none.</summary>
    Recipe = 2,
}

/// <summary>The board feet one wood needs for a set of products, and its price per board foot.</summary>
/// <param name="Wood">The wood type name as first written in a recipe.</param>
/// <param name="BoardFeet">The board feet needed, including each part's waste allowance.</param>
/// <param name="PricePerBoardFoot">The price per board foot in USD, or <see langword="null"/> when unknown.</param>
/// <param name="PriceSource">Where the price came from.</param>
public sealed record LumberPlanRow(string Wood, decimal BoardFeet, decimal? PricePerBoardFoot, LumberPriceSource PriceSource);

/// <summary>
/// Totals the lumber a set of products needs, one row per wood type. A wood type name already names its species, thickness
/// and grade, so different thicknesses or grades stay on separate rows. Unlike <see cref="LumberEstimator"/>, a wood with no
/// price is kept with an unknown price instead of failing the whole calculation.
/// </summary>
public static class LumberPlanCalculator
{
    private const decimal CubicInchesPerBoardFoot = 144m;

    /// <summary>Calculates the rows.</summary>
    /// <param name="items">The products to make; recipes are expected to be valid already.</param>
    /// <param name="woodTypePrices">The current price per board foot of each wood type by name, or null for no price.</param>
    /// <returns>One row per wood, ordered by name.</returns>
    /// <exception cref="OverflowException">The quantities are too large to calculate.</exception>
    public static IReadOnlyList<LumberPlanRow> Calculate(IReadOnlyList<LumberPlanItem> items, IReadOnlyDictionary<string, decimal?> woodTypePrices)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(woodTypePrices);
        var totals = new Dictionary<string, (string Name, decimal BoardFeet, decimal? RecipePrice)>(StringComparer.OrdinalIgnoreCase);
        foreach (LumberPlanItem item in items)
        {
            foreach (LumberPlanPart part in item.Parts)
            {
                int pieces = checked(item.Quantity * part.Quantity);
                foreach (LumberPlanStrip strip in part.Strips)
                {
                    string wood = strip.Wood.Trim();
                    decimal boardFeet = checked(part.LengthInches * part.ThicknessInches * strip.WidthInches * strip.Count * pieces
                        / CubicInchesPerBoardFoot * (1m + (part.WastePercent / 100m)));
                    totals.TryGetValue(wood, out var existing);
                    decimal? recipePrice = (existing.RecipePrice, strip.RecipePricePerBoardFoot) switch
                    {
                        (decimal current, decimal next) => Math.Max(current, next),
                        (null, decimal next) => next,
                        (decimal current, null) => current,
                        _ => null,
                    };
                    totals[wood] = (existing.Name ?? wood, checked(existing.BoardFeet + boardFeet), recipePrice);
                }
            }
        }

        return
        [
            .. totals.Values
                .OrderBy(total => total.Name, StringComparer.OrdinalIgnoreCase)
                .Select(total => Row(total.Name, total.BoardFeet, total.RecipePrice, woodTypePrices)),
        ];
    }

    // The wood type's current price wins; the recipe's saved price (the highest one when recipes differ) is the fallback.
    private static LumberPlanRow Row(string wood, decimal boardFeet, decimal? recipePrice, IReadOnlyDictionary<string, decimal?> woodTypePrices)
    {
        decimal? typePrice = woodTypePrices.FirstOrDefault(pair => string.Equals(pair.Key.Trim(), wood, StringComparison.OrdinalIgnoreCase)).Value;
        if (typePrice is decimal current)
        {
            return new LumberPlanRow(wood, boardFeet, current, LumberPriceSource.WoodType);
        }

        return recipePrice is decimal saved
            ? new LumberPlanRow(wood, boardFeet, saved, LumberPriceSource.Recipe)
            : new LumberPlanRow(wood, boardFeet, null, LumberPriceSource.Missing);
    }
}
