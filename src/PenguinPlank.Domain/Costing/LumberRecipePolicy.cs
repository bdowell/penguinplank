using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Costing;

/// <summary>Validates a complete recipe before it is saved or used for an estimate.</summary>
public static class LumberRecipePolicy
{
    private const decimal MaximumDimension = 99999999.9999m;
    private const decimal MaximumRate = 9999999999999.999999m;

    /// <summary>Validates finished dimensions, construction, and strip groups.</summary>
    /// <param name="recipe">The recipe to validate.</param>
    /// <param name="strips">The strip groups in one finished product.</param>
    /// <returns>A success or a caller-safe validation error.</returns>
    public static Result Validate(LumberRecipe recipe, IReadOnlyList<LumberRecipeStrip> strips)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(strips);

        if (recipe.VariantId == Guid.Empty || !Enum.IsDefined(recipe.Grain))
        {
            return Result.Failure(ErrorCode.Validation, "A variant and a valid grain orientation are required.");
        }

        if (!IsDimension(recipe.LengthInches) || !IsDimension(recipe.WidthInches)
            || !IsDimension(recipe.ThicknessInches))
        {
            return Result.Failure(ErrorCode.InvalidDimension, "Finished dimensions must be positive inches with at most four decimal places.");
        }

        if (recipe.WastePercent < 0 || recipe.WastePercent > MaximumDimension
            || decimal.Round(recipe.WastePercent, 4) != recipe.WastePercent)
        {
            return Result.Failure(ErrorCode.Validation, "Waste must be a nonnegative percentage with at most four decimal places.");
        }

        if (strips.Count == 0)
        {
            return Result.Failure(ErrorCode.Validation, "At least one strip group is required.");
        }

        decimal remainingWidth = recipe.WidthInches;
        foreach (LumberRecipeStrip strip in strips)
        {
            if (strip is null || strip.WoodSpeciesId == Guid.Empty || strip.Count <= 0
                || !IsDimension(strip.WidthInches))
            {
                return Result.Failure(ErrorCode.Validation, "Each strip group needs a wood species, positive count, and positive width in inches.");
            }

            if (strip.PricePerBoardFoot is decimal price
                && (price < 0 || price > MaximumRate || decimal.Round(price, 6) != price))
            {
                return Result.Failure(ErrorCode.Validation, "A price must be nonnegative and have at most six decimal places.");
            }

            decimal groupWidth = strip.WidthInches * strip.Count;
            if (groupWidth > remainingWidth)
            {
                return Result.Failure(ErrorCode.InvalidDimension, "The strip widths must add up to the finished width.");
            }

            remainingWidth -= groupWidth;
        }

        return remainingWidth == 0
            ? Result.Success()
            : Result.Failure(ErrorCode.InvalidDimension, "The strip widths must add up to the finished width.");
    }

    private static bool IsDimension(decimal value) =>
        value > 0 && value <= MaximumDimension && decimal.Round(value, 4) == value;
}
