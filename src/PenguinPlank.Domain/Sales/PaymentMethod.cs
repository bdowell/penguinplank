namespace PenguinPlank.Domain.Sales;

/// <summary>The payment method recorded on a sale. Card details are never stored.</summary>
public enum PaymentMethod
{
    Cash = 0,
    Card = 1,
}

