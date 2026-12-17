namespace PenguinPlank.Application.Wholesale;

/// <summary>
/// Result of importing a Willaphant order into the Faire order system.
/// </summary>
/// <param name="OrderId">The FaireOrder.Id that was created or found.</param>
/// <param name="WasNewOrder">True if a new order was created; false if an existing duplicate was found.</param>
/// <param name="LineCount">The number of line items in the order.</param>
public sealed record ImportOrderResult(
    Guid OrderId,
    bool WasNewOrder,
    int LineCount);
