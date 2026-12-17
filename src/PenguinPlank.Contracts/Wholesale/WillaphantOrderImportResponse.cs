namespace PenguinPlank.Contracts.Wholesale;

/// <summary>
/// Result of importing a Willaphant order.
/// </summary>
/// <param name="OrderId">The database ID of the imported (or existing) order.</param>
/// <param name="WasNewOrder">True if this was a new order; false if it was a duplicate (already imported).</param>
/// <param name="LineCount">The number of line items in the order.</param>
public sealed record WillaphantOrderImportResponse(
    Guid OrderId,
    bool WasNewOrder,
    int LineCount);
