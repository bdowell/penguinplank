using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Costing;

/// <summary>Validates the editable values of a wood type before it is saved.</summary>
public static class WoodTypePolicy
{
    /// <summary>The longest permitted wood type name.</summary>
    public const int MaximumNameLength = 100;

    private const decimal MaximumRate = 9999999999999.999999m;
    private const int PriceDecimalPlaces = 6;

    /// <summary>Trims a candidate name so that comparisons and storage use one form.</summary>
    /// <param name="name">The candidate name; null is treated as empty.</param>
    /// <returns>The name without leading or trailing whitespace.</returns>
    public static string NormalizeName(string? name) => (name ?? string.Empty).Trim();

    /// <summary>Validates a wood type name and its price per board foot.</summary>
    /// <param name="name">The candidate name.</param>
    /// <param name="pricePerBoardFoot">The candidate price in USD per board foot.</param>
    /// <returns>A success or a caller-safe validation error.</returns>
    public static Result Validate(string? name, decimal? pricePerBoardFoot)
    {
        string normalized = NormalizeName(name);
        if (normalized.Length == 0 || normalized.Length > MaximumNameLength)
        {
            return Result.Failure(ErrorCode.Validation, $"A wood type needs a name of 1 to {MaximumNameLength} characters.");
        }

        if (pricePerBoardFoot is not decimal price)
        {
            return Result.Failure(ErrorCode.Validation, "A wood type needs a price per board foot.");
        }

        if (price < 0 || price > MaximumRate || decimal.Round(price, PriceDecimalPlaces) != price)
        {
            return Result.Failure(ErrorCode.Validation, "The price must be nonnegative with at most six decimal places.");
        }

        return Result.Success();
    }
}
