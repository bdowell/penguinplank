namespace PenguinPlank.Domain.Sales;

/// <summary>Converts a <see cref="PaymentMethod"/> to and from the label stored and exchanged with clients.</summary>
/// <remarks>
/// Only the two member names are accepted (requirement 9.2). A number, a card-like value, or any other text is
/// refused, so a value that resembles a card number or token can never be stored or echoed.
/// </remarks>
public static class PaymentMethodNames
{
    /// <summary>Gets the label stored for a payment method.</summary>
    /// <param name="method">The payment method.</param>
    /// <returns>The member name, <c>Cash</c> or <c>Card</c>.</returns>
    public static string ToStored(PaymentMethod method) => method.ToString();

    /// <summary>Parses a payment method name, ignoring case and surrounding whitespace.</summary>
    /// <param name="value">The requested payment method name.</param>
    /// <param name="method">The parsed method when the name is <c>Cash</c> or <c>Card</c>.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> names a defined payment method.</returns>
    public static bool TryParse(string? value, out PaymentMethod method)
    {
        method = PaymentMethod.Cash;
        string? name = value?.Trim();
        if (string.Equals(name, nameof(PaymentMethod.Cash), StringComparison.OrdinalIgnoreCase))
        {
            method = PaymentMethod.Cash;
            return true;
        }

        if (string.Equals(name, nameof(PaymentMethod.Card), StringComparison.OrdinalIgnoreCase))
        {
            method = PaymentMethod.Card;
            return true;
        }

        return false;
    }
}
