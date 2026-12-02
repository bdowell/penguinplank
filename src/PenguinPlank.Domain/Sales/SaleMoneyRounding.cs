namespace PenguinPlank.Domain.Sales;

/// <summary>
/// The single rounding rule for sale money: whole cents, midpoint away from zero.
/// </summary>
public static class SaleMoneyRounding
{
    /// <summary>The number of decimal places in a USD cent amount.</summary>
    public const int CentsDecimalPlaces = 2;

    /// <summary>The fixed midpoint mode applied to every sale amount.</summary>
    public const MidpointRounding Mode = MidpointRounding.AwayFromZero;

    /// <summary>Rounds <paramref name="amount"/> to whole cents, rounding midpoints away from zero.</summary>
    /// <param name="amount">The unrounded amount in USD.</param>
    /// <returns>The amount rounded to <see cref="CentsDecimalPlaces"/> places.</returns>
    public static decimal RoundToCents(decimal amount) =>
        decimal.Round(amount, CentsDecimalPlaces, Mode);
}
