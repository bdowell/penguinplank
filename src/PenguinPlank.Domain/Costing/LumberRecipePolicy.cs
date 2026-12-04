using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Costing;

/// <summary>One recipe part together with its wood strip groups.</summary>
/// <param name="Part">The part.</param>
/// <param name="Strips">The strip groups across the part's finished width.</param>
public sealed record LumberPartDetail(LumberRecipePart Part, IReadOnlyList<LumberRecipeStrip> Strips);

/// <summary>Validates a complete recipe before it is saved or used for an estimate.</summary>
public static class LumberRecipePolicy
{
    /// <summary>The most parts a recipe may have.</summary>
    public const int MaximumParts = 20;

    /// <summary>The most identical pieces one part may stand for.</summary>
    public const int MaximumPartQuantity = 100;

    /// <summary>The longest permitted part name.</summary>
    public const int MaximumPartNameLength = 100;

    private const decimal MaximumDimension = 99999999.9999m;
    private const decimal MaximumRate = 9999999999999.999999m;

    /// <summary>Validates the part list, and each part's construction, dimensions and strip groups.</summary>
    /// <param name="recipe">The recipe to validate.</param>
    /// <param name="parts">The parts of one finished product, each with its strip groups.</param>
    /// <returns>A success or a caller-safe validation error.</returns>
    public static Result Validate(LumberRecipe recipe, IReadOnlyList<LumberPartDetail> parts)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(parts);
        if (recipe.VariantId == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "A variant is required.");
        }

        if (parts.Count is 0 or > MaximumParts)
        {
            return Result.Failure(ErrorCode.Validation, $"A recipe needs 1 to {MaximumParts} parts.");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (LumberPartDetail detail in parts)
        {
            if (detail?.Part is null || detail.Strips is null)
            {
                return Result.Failure(ErrorCode.Validation, "Each part needs its own wood groups.");
            }

            Result result = ValidatePart(detail.Part, detail.Strips);
            if (result.IsFailure)
            {
                return result;
            }

            if (!names.Add(detail.Part.Name.Trim()))
            {
                return Result.Failure(ErrorCode.Validation, "Each part needs a different name.");
            }
        }

        return Result.Success();
    }

    private static Result ValidatePart(LumberRecipePart part, IReadOnlyList<LumberRecipeStrip> strips)
    {
        string name = part.Name?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.Length > MaximumPartNameLength)
        {
            return Result.Failure(ErrorCode.Validation, $"Each part needs a name of 1 to {MaximumPartNameLength} characters.");
        }

        if (part.Quantity is < 1 or > MaximumPartQuantity)
        {
            return Result.Failure(ErrorCode.Validation, $"The quantity of '{name}' must be from 1 to {MaximumPartQuantity}.");
        }

        if (!Enum.IsDefined(part.Grain))
        {
            return Result.Failure(ErrorCode.Validation, $"'{name}' needs a valid grain orientation.");
        }

        if (!IsDimension(part.LengthInches) || !IsDimension(part.WidthInches) || !IsDimension(part.ThicknessInches))
        {
            return Result.Failure(ErrorCode.InvalidDimension, $"The finished dimensions of '{name}' must be positive inches with at most four decimal places.");
        }

        if (part.WastePercent < 0 || part.WastePercent > MaximumDimension
            || decimal.Round(part.WastePercent, 4) != part.WastePercent)
        {
            return Result.Failure(ErrorCode.Validation, $"The waste of '{name}' must be a nonnegative percentage with at most four decimal places.");
        }

        if (strips.Count == 0)
        {
            return Result.Failure(ErrorCode.Validation, $"'{name}' needs at least one strip group.");
        }

        decimal remainingWidth = part.WidthInches;
        foreach (LumberRecipeStrip strip in strips)
        {
            if (strip is null || strip.WoodSpeciesId == Guid.Empty || strip.Count <= 0
                || !IsDimension(strip.WidthInches))
            {
                return Result.Failure(ErrorCode.Validation, $"Each strip group of '{name}' needs a wood species, positive count, and positive width in inches.");
            }

            if (strip.PricePerBoardFoot is decimal price
                && (price < 0 || price > MaximumRate || decimal.Round(price, 6) != price))
            {
                return Result.Failure(ErrorCode.Validation, "A price must be nonnegative and have at most six decimal places.");
            }

            decimal groupWidth = strip.WidthInches * strip.Count;
            if (groupWidth > remainingWidth)
            {
                return Result.Failure(ErrorCode.InvalidDimension, $"The strip widths of '{name}' must add up to its finished width.");
            }

            remainingWidth -= groupWidth;
        }

        return remainingWidth == 0
            ? Result.Success()
            : Result.Failure(ErrorCode.InvalidDimension, $"The strip widths of '{name}' must add up to its finished width.");
    }

    private static bool IsDimension(decimal value) =>
        value > 0 && value <= MaximumDimension && decimal.Round(value, 4) == value;
}
