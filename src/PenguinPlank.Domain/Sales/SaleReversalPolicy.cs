using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Sales;

/// <summary>
/// Decides the quantities a full sale reversal compensates (requirements 10.10, 10.11).
/// </summary>
public static class SaleReversalPolicy
{
    /// <summary>
    /// Returns, per line in order, the sold quantity minus the already-returned quantity. Fails with
    /// <see cref="ErrorCode.SaleAlreadyReversed"/> when the sale was already fully reversed.
    /// </summary>
    /// <param name="lines">The sale lines.</param>
    /// <param name="alreadyFullyReversed">Whether a full reversal already exists for the sale.</param>
    /// <returns>The reversible quantity per line, or a failure.</returns>
    public static Result<IReadOnlyList<int>> CalculateReversibleQuantities(
        IReadOnlyList<SaleLineSnapshot> lines,
        bool alreadyFullyReversed)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (alreadyFullyReversed)
        {
            return Result.Failure<IReadOnlyList<int>>(ErrorCode.SaleAlreadyReversed, "The sale has already been reversed.");
        }

        var quantities = new int[lines.Count];
        for (int index = 0; index < lines.Count; index++)
        {
            SaleLineSnapshot line = lines[index];
            int reversible = line.SoldQuantity - line.ReturnedQuantity;
            if (line.SoldQuantity < 0 || line.ReturnedQuantity < 0 || reversible < 0)
            {
                return Result.Failure<IReadOnlyList<int>>(
                    ErrorCode.Validation,
                    "A sale line has inconsistent sold and returned quantities.");
            }

            quantities[index] = reversible;
        }

        return Result.Success<IReadOnlyList<int>>(quantities);
    }

    /// <summary>
    /// Calculates the money a reversal takes back: the grand total collected, less the refunds already paid out on
    /// returns, as a negative amount in whole cents. It is never positive, so refunds above the total cannot make a
    /// reversal add revenue.
    /// </summary>
    /// <param name="grandTotal">The grand total of the original sale.</param>
    /// <param name="refundedTotal">The sum of the refunds already recorded on returns of the sale.</param>
    /// <returns>The reversal amount, zero or less.</returns>
    public static decimal CalculateReversedAmount(decimal grandTotal, decimal refundedTotal) =>
        -Math.Max(0m, SaleMoneyRounding.RoundToCents(grandTotal - refundedTotal));
}
