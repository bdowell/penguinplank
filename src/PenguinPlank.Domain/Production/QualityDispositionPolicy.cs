using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>Validates quality dispositions at batch completion (requirements 5.1, 5.2).</summary>
public static class QualityDispositionPolicy
{
    /// <summary>
    /// Requires accepted, rework and scrap to be non-negative and to sum to the line quantity.
    /// </summary>
    /// <param name="lineQuantity">The batch line or sublot quantity.</param>
    /// <param name="accepted">The accepted quantity.</param>
    /// <param name="rework">The rework quantity.</param>
    /// <param name="scrap">The scrap quantity.</param>
    /// <returns>
    /// Success; <see cref="ErrorCode.Validation"/> for a negative value; or
    /// <see cref="ErrorCode.DispositionIncomplete"/> when the sum differs from the line quantity.
    /// </returns>
    public static Result ValidateDispositionSumsToQuantity(int lineQuantity, int accepted, int rework, int scrap)
    {
        if (accepted < 0 || rework < 0 || scrap < 0)
        {
            return Result.Failure(ErrorCode.Validation, "Disposition quantities must not be negative.");
        }

        long total = (long)accepted + rework + scrap;
        return total == lineQuantity
            ? Result.Success()
            : Result.Failure(
                ErrorCode.DispositionIncomplete,
                "Accepted, rework and scrap quantities must add up to the line quantity.");
    }
}
