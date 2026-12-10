using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;

namespace PenguinPlank.Application.Costing;

/// <summary>One saved strip group with the species name needed for an order estimate.</summary>
/// <param name="Strip">The saved strip group.</param>
/// <param name="WoodName">The name of its wood species.</param>
public sealed record NamedRecipeStrip(LumberRecipeStrip Strip, string WoodName);

/// <summary>One saved recipe part with its named strip groups.</summary>
/// <param name="Part">The saved part.</param>
/// <param name="Strips">Its wood strip groups.</param>
public sealed record NamedRecipePart(LumberRecipePart Part, IReadOnlyList<NamedRecipeStrip> Strips);

/// <summary>One saved recipe and the number of finished products required.</summary>
/// <param name="Recipe">The saved recipe.</param>
/// <param name="Parts">Its parts, each with its wood strip groups.</param>
/// <param name="Quantity">The number of finished products.</param>
public sealed record LumberOrderItem(LumberRecipe Recipe, IReadOnlyList<NamedRecipePart> Parts, int Quantity);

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

        var products = new List<LumberProduct>();
        try
        {
            foreach (LumberOrderItem item in items)
            {
                if (item is null || item.Recipe is null || item.Parts is null || item.Quantity <= 0
                    || item.Parts.Any(part => part?.Part is null || part.Strips is null
                        || part.Strips.Any(strip => strip?.Strip is null)))
                {
                    return Result.Failure<IReadOnlyList<LumberRequirement>>(ErrorCode.Validation, "Each order item needs a recipe and a positive quantity.");
                }

                Result validation = LumberRecipePolicy.Validate(
                    item.Recipe,
                    [.. item.Parts.Select(part => new LumberPartDetail(part.Part, [.. part.Strips.Select(strip => strip.Strip)]))]);
                if (validation.IsFailure)
                {
                    return Result.Failure<IReadOnlyList<LumberRequirement>>(validation.Error);
                }

                if (item.Parts.Any(part => part.Strips.Any(strip =>
                    string.IsNullOrWhiteSpace(strip.WoodName) || strip.Strip.PricePerBoardFoot is null)))
                {
                    return Result.Failure<IReadOnlyList<LumberRequirement>>(ErrorCode.Validation, "Every strip needs a wood name and a price per board foot before estimating.");
                }

                foreach (NamedRecipePart part in item.Parts)
                {
                    products.Add(new LumberProduct(
                        part.Part.LengthInches,
                        part.Part.WidthInches,
                        part.Part.ThicknessInches,
                        checked(item.Quantity * part.Part.Quantity),
                        part.Part.WastePercent,
                        [.. part.Strips.Select(strip => new LumberStrip(
                            strip.WoodName,
                            strip.Strip.Count,
                            strip.Strip.WidthInches,
                            // A strip without a price was rejected above, so every price is present here.
                            strip.Strip.PricePerBoardFoot!.Value))]));
                }
            }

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
