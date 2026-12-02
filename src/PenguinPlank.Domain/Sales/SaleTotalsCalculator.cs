using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Sales;

/// <summary>The money and quantity of one sale line, in USD.</summary>
/// <param name="Quantity">The whole-unit quantity sold.</param>
/// <param name="UnitPrice">The unit price.</param>
/// <param name="LineDiscount">The discount applied to the whole line.</param>
/// <param name="Tax">The tax charged on the line.</param>
public sealed record SaleLineMoney(int Quantity, decimal UnitPrice, decimal LineDiscount, decimal Tax);

/// <summary>The rounded amounts of a sale: one entry per submitted line, in order, and the header totals.</summary>
/// <param name="Subtotal">The sum of the line gross amounts before discount and tax.</param>
/// <param name="DiscountTotal">The sum of the line discounts.</param>
/// <param name="TaxTotal">The sum of the line taxes.</param>
/// <param name="GrandTotal">The subtotal, less the discount total, plus the tax total.</param>
/// <param name="Lines">The lines with every amount rounded to whole cents.</param>
public sealed record SaleTotals(
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal GrandTotal,
    IReadOnlyList<SaleLineMoney> Lines);

/// <summary>
/// Validates the lines of a sale and calculates its rounded totals (requirements 9.1, 9.10, 9.11).
/// </summary>
/// <remarks>
/// <para>
/// Every submitted amount is checked as given, then rounded to whole cents with <see cref="SaleMoneyRounding"/>, then
/// checked again, so rounding can neither hide a negative amount nor push a discount above its line. Header totals
/// are sums of the rounded line amounts, so they always equal what the lines show.
/// </para>
/// <para>
/// The size limits keep every amount and total inside the <c>decimal(19,4)</c> money columns, so an absurd input is a
/// validation failure instead of a database overflow. The function reads no clock or database.
/// </para>
/// </remarks>
public static class SaleTotalsCalculator
{
    /// <summary>The most lines one sale may hold.</summary>
    public const int MaximumLines = 100;

    /// <summary>The largest whole-unit quantity of one line.</summary>
    public const int MaximumQuantity = 10_000;

    /// <summary>The largest unit price, line discount, or line tax, in USD.</summary>
    public const decimal MaximumAmount = 10_000_000m;

    /// <summary>Validates <paramref name="lines"/> and calculates the rounded line amounts and header totals.</summary>
    /// <param name="lines">The submitted lines.</param>
    /// <returns>The totals, or a <see cref="ErrorCode.Validation"/> failure naming the first problem.</returns>
    public static Result<SaleTotals> Calculate(IReadOnlyList<SaleLineMoney>? lines)
    {
        if (lines is null || lines.Count == 0)
        {
            return Result.Failure<SaleTotals>(ErrorCode.Validation, "A sale needs at least one line.");
        }

        if (lines.Count > MaximumLines)
        {
            return Result.Failure<SaleTotals>(ErrorCode.Validation, $"A sale can hold at most {MaximumLines} lines.");
        }

        var rounded = new List<SaleLineMoney>(lines.Count);
        decimal subtotal = 0m;
        decimal discountTotal = 0m;
        decimal taxTotal = 0m;
        foreach (SaleLineMoney line in lines)
        {
            Result<SaleLineMoney> roundedLine = RoundLine(line);
            if (roundedLine.IsFailure)
            {
                return Result.Failure<SaleTotals>(roundedLine.Error);
            }

            rounded.Add(roundedLine.Value);
            subtotal += roundedLine.Value.UnitPrice * roundedLine.Value.Quantity;
            discountTotal += roundedLine.Value.LineDiscount;
            taxTotal += roundedLine.Value.Tax;
        }

        return Result.Success(new SaleTotals(subtotal, discountTotal, taxTotal, subtotal - discountTotal + taxTotal, rounded));
    }

    private static Result<SaleLineMoney> RoundLine(SaleLineMoney? line)
    {
        if (line is null)
        {
            return Result.Failure<SaleLineMoney>(ErrorCode.Validation, "A sale line is required.");
        }

        if (line.Quantity > MaximumQuantity
            || line.UnitPrice > MaximumAmount
            || line.LineDiscount > MaximumAmount
            || line.Tax > MaximumAmount)
        {
            return Result.Failure<SaleLineMoney>(ErrorCode.Validation, "A sale line quantity or amount is larger than allowed.");
        }

        Result submitted = SaleLineValidationPolicy.Validate(line.UnitPrice, line.LineDiscount, line.Tax, line.Quantity);
        if (submitted.IsFailure)
        {
            return Result.Failure<SaleLineMoney>(submitted.Error);
        }

        var rounded = new SaleLineMoney(
            line.Quantity,
            SaleMoneyRounding.RoundToCents(line.UnitPrice),
            SaleMoneyRounding.RoundToCents(line.LineDiscount),
            SaleMoneyRounding.RoundToCents(line.Tax));
        Result afterRounding = SaleLineValidationPolicy.Validate(rounded.UnitPrice, rounded.LineDiscount, rounded.Tax, rounded.Quantity);
        return afterRounding.IsFailure ? Result.Failure<SaleLineMoney>(afterRounding.Error) : Result.Success(rounded);
    }
}
