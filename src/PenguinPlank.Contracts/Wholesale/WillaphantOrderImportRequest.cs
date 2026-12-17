namespace PenguinPlank.Contracts.Wholesale;

/// <summary>
/// Request to import a parsed Willaphant order with resolved SKU mappings.
/// </summary>
/// <param name="Order">The parsed order data.</param>
/// <param name="LineVariantIds">Map of line position (1-indexed) to selected ProductVariant.Id.</param>
public sealed record WillaphantOrderImportRequest(
    WillaphantOrderData Order,
    IReadOnlyDictionary<int, Guid> LineVariantIds);

/// <summary>
/// Parsed order data for import.
/// </summary>
/// <param name="OrderNumber">The external order number.</param>
/// <param name="OrderDate">The order placement date, if extracted.</param>
/// <param name="ShipDate">The ship-by date.</param>
/// <param name="RetailerName">The retailer name, if extracted.</param>
/// <param name="Lines">The order line items.</param>
public sealed record WillaphantOrderData(
    string OrderNumber,
    DateOnly? OrderDate,
    DateOnly ShipDate,
    string? RetailerName,
    IReadOnlyList<WillaphantLineData> Lines);

/// <summary>
/// A single line item for import.
/// </summary>
/// <param name="Position">1-indexed line position.</param>
/// <param name="Sku">The SKU from the email, if present.</param>
/// <param name="Description">Product description.</param>
/// <param name="Quantity">Ordered quantity.</param>
/// <param name="UnitPrice">Unit price.</param>
public sealed record WillaphantLineData(
    int Position,
    string? Sku,
    string Description,
    int Quantity,
    decimal UnitPrice);
