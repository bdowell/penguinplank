using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>Validates sublot splits of a batch line (requirements 4.4, 4.5).</summary>
public static class SublotSplitPolicy
{
    /// <summary>
    /// Requires at least one sublot, each with a positive whole quantity, whose total equals the parent quantity.
    /// </summary>
    /// <param name="parentQuantity">The quantity being split.</param>
    /// <param name="sublotQuantities">The requested sublot quantities.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateQuantitiesSumToParent(int parentQuantity, IReadOnlyCollection<int> sublotQuantities)
    {
        ArgumentNullException.ThrowIfNull(sublotQuantities);

        if (sublotQuantities.Count == 0)
        {
            return Result.Failure(ErrorCode.Validation, "A split requires at least one sublot.");
        }

        if (sublotQuantities.Any(quantity => quantity <= 0))
        {
            return Result.Failure(ErrorCode.Validation, "Each sublot quantity must be a positive whole number.");
        }

        long total = sublotQuantities.Sum(static quantity => (long)quantity);
        return total == parentQuantity
            ? Result.Success()
            : Result.Failure(ErrorCode.Validation, "The sublot quantities must add up to the quantity being split.");
    }
}
