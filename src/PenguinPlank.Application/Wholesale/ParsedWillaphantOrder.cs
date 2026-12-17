namespace PenguinPlank.Application.Wholesale;

/// <summary>A Willaphant order extracted from an email notification.</summary>
/// <param name="OrderNumber">The external order number (e.g., "WP-12345").</param>
/// <param name="OrderDate">The date the order was placed, or null if not found.</param>
/// <param name="ShipDate">The date the order should ship by.</param>
/// <param name="RetailerName">The name of the retailer, or null if not found.</param>
/// <param name="LineItems">The ordered line items.</param>
public sealed record ParsedWillaphantOrder(
    string OrderNumber,
    DateOnly? OrderDate,
    DateOnly ShipDate,
    string? RetailerName,
    IReadOnlyList<ParsedWillaphantLineItem> LineItems);

/// <summary>A line item from a Willaphant order email.</summary>
/// <param name="Position">1-indexed position in the order.</param>
/// <param name="Sku">The SKU if present, or null.</param>
/// <param name="Description">Product description.</param>
/// <param name="Quantity">Quantity ordered.</param>
/// <param name="UnitPrice">Price per unit in dollars.</param>
public sealed record ParsedWillaphantLineItem(
    int Position,
    string? Sku,
    string Description,
    int Quantity,
    decimal UnitPrice);
