namespace PenguinPlank.Domain.Costing;

/// <summary>A group of equal-width strips in one finished board, priced per board foot.</summary>
/// <param name="Wood">The wood type.</param>
/// <param name="Count">The number of strips.</param>
/// <param name="WidthInches">The finished width of each strip, in inches.</param>
/// <param name="PricePerBoardFoot">The purchase price per board foot, in USD.</param>
public sealed record LumberStrip(string Wood, int Count, decimal WidthInches, decimal PricePerBoardFoot);

/// <summary>Finished dimensions and wood composition for one product in an order.</summary>
/// <param name="LengthInches">Finished length in inches.</param>
/// <param name="WidthInches">Finished width in inches.</param>
/// <param name="ThicknessInches">Finished thickness in inches.</param>
/// <param name="Quantity">Number of products in the order.</param>
/// <param name="WastePercent">Additional purchasing allowance as a percentage of finished volume.</param>
/// <param name="Strips">The strip groups across the finished width.</param>
public sealed record LumberProduct(
    decimal LengthInches,
    decimal WidthInches,
    decimal ThicknessInches,
    int Quantity,
    decimal WastePercent,
    IReadOnlyList<LumberStrip> Strips);

/// <summary>An estimated purchasing requirement for one wood and price.</summary>
/// <param name="Wood">The wood type.</param>
/// <param name="PricePerBoardFoot">The purchase price per board foot in USD.</param>
/// <param name="BoardFeet">The estimated board feet including waste allowance.</param>
/// <param name="Cost">The estimated material cost in USD, before rounding.</param>
public sealed record LumberRequirement(string Wood, decimal PricePerBoardFoot, decimal BoardFeet, decimal Cost);

/// <summary>Estimates lumber purchases from finished volume rather than a cutting plan.</summary>
public static class LumberEstimator
{
    /// <summary>
    /// Calculates order requirements by wood and price. Strip widths must add up to the finished
    /// width; each product's waste allowance is applied before quantities are aggregated.
    /// </summary>
    /// <param name="products">Products and quantities in the order.</param>
    /// <returns>Requirements grouped by wood name and price, without intermediate rounding.</returns>
    /// <exception cref="ArgumentNullException">The order is null.</exception>
    /// <exception cref="ArgumentException">A product or strip has invalid values.</exception>
    public static IReadOnlyList<LumberRequirement> Estimate(IReadOnlyList<LumberProduct> products)
    {
        ArgumentNullException.ThrowIfNull(products);

        var requirements = new Dictionary<(string Wood, decimal Price), decimal>();
        foreach (LumberProduct product in products)
        {
            if (product is null || product.LengthInches <= 0 || product.WidthInches <= 0
                || product.ThicknessInches <= 0 || product.Quantity <= 0
                || product.WastePercent < 0 || product.Strips is null || product.Strips.Count == 0)
            {
                throw new ArgumentException("Each product needs positive dimensions and quantity, a nonnegative waste allowance, and at least one strip.", nameof(products));
            }

            decimal width = 0;
            foreach (LumberStrip strip in product.Strips)
            {
                if (strip is null || string.IsNullOrWhiteSpace(strip.Wood) || strip.Count <= 0
                    || strip.WidthInches <= 0 || strip.PricePerBoardFoot < 0)
                {
                    throw new ArgumentException("Each strip needs a wood type, positive count and width, and a nonnegative price.", nameof(products));
                }

                width += strip.Count * strip.WidthInches;
            }

            if (width != product.WidthInches)
            {
                throw new ArgumentException("The finished strip widths must add up to the finished product width.", nameof(products));
            }

            foreach (LumberStrip strip in product.Strips)
            {
                decimal boardFeet = product.LengthInches * product.ThicknessInches * strip.WidthInches
                    * strip.Count * product.Quantity / 144m * (1m + (product.WastePercent / 100m));
                var key = (strip.Wood.Trim().ToUpperInvariant(), strip.PricePerBoardFoot);
                requirements.TryGetValue(key, out decimal existing);
                requirements[key] = existing + boardFeet;
            }
        }

        return requirements
            .OrderBy(item => item.Key.Wood, StringComparer.Ordinal)
            .ThenBy(item => item.Key.Price)
            .Select(item => new LumberRequirement(item.Key.Wood, item.Key.Price, item.Value, item.Value * item.Key.Price))
            .ToArray();
    }
}
