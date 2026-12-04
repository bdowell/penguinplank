using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;

namespace PenguinPlank.Application.Costing;

/// <summary>One saved strip group with the species name needed for an order estimate.</summary>
/// <param name="Strip">The saved strip group.</param>
/// <param name="WoodName">The name of its wood species.</param>
public sealed record NamedRecipeStrip(LumberRecipeStrip Strip, string WoodName);

/// <summary>One saved recipe and the number of finished products required.</summary>
/// <param name="Recipe">The saved recipe.</param>
/// <param name="Strips">Its wood strip groups.</param>
/// <param name="Quantity">The number of finished products.</param>
public sealed record LumberOrderItem(LumberRecipe Recipe, IReadOnlyList<NamedRecipeStrip> Strips, int Quantity);

/// <summary>Calculates an order from saved recipes without silently pricing missing wood at zero.</summary>
public static class LumberOrderEstimator
{
    /// <summary>Validates recipes and calculates purchasing requirements by wood and price.</summary>
    /// <param name="items">The recipes and quantities in the order.</param>
    /// <returns>The estimated requirements, or a caller-safe validation failure.</returns>
    public static Result<IReadOnlyList<LumberRequirement>> Estimate(IReadOnlyList<LumberOrderItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return Result.Failure<IReadOnlyList<LumberRequirement>>(ErrorCode.Validation, "Add at least one product to the order.");
        }

        var products = new List<LumberProduct>(items.Count);
        foreach (LumberOrderItem item in items)
        {
            if (item is null || item.Recipe is null || item.Strips is null || item.Quantity <= 0
                || item.Strips.Any(strip => strip is null || strip.Strip is null))
            {
                return Result.Failure<IReadOnlyList<LumberRequirement>>(ErrorCode.Validation, "Each order item needs a recipe and a positive quantity.");
            }

            Result validation = LumberRecipePolicy.Validate(item.Recipe, item.Strips.Select(strip => strip.Strip).ToArray());
            if (validation.IsFailure)
            {
                return Result.Failure<IReadOnlyList<LumberRequirement>>(validation.Error);
            }

            if (item.Strips.Any(strip => string.IsNullOrWhiteSpace(strip.WoodName) || strip.Strip.PricePerBoardFoot is null))
            {
                return Result.Failure<IReadOnlyList<LumberRequirement>>(ErrorCode.Validation, "Every strip needs a wood name and a price per board foot before estimating.");
            }

            products.Add(new LumberProduct(
                item.Recipe.LengthInches,
                item.Recipe.WidthInches,
                item.Recipe.ThicknessInches,
                item.Quantity,
                item.Recipe.WastePercent,
                item.Strips.Select(strip => new LumberStrip(
                    strip.WoodName,
                    strip.Strip.Count,
                    strip.Strip.WidthInches,
                    strip.Strip.PricePerBoardFoot!.Value)).ToArray()));
        }

        try
        {
            IReadOnlyList<LumberRequirement> requirements = LumberEstimator.Estimate(products);
            _ = requirements.Sum(requirement => requirement.BoardFeet);
            _ = requirements.Sum(requirement => requirement.Cost);
            return Result.Success(requirements);
        }
        catch (OverflowException)
        {
            return Result.Failure<IReadOnlyList<LumberRequirement>>(ErrorCode.Validation, "The order is too large to calculate. Reduce its dimensions, quantities, waste, or prices.");
        }
    }
}
