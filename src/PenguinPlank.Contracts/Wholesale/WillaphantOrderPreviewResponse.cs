namespace PenguinPlank.Contracts.Wholesale;

/// <summary>
/// Preview of a parsed Willaphant order with SKU match status for each line.
/// </summary>
/// <param name="OrderNumber">The external order number (e.g., "WP-12345").</param>
/// <param name="OrderDate">The order placement date, if extracted.</param>
/// <param name="ShipDate">The ship-by date.</param>
/// <param name="RetailerName">The retailer name, if extracted.</param>
/// <param name="Lines">The order line items with match status.</param>
public sealed record WillaphantOrderPreviewResponse(
    string OrderNumber,
    DateOnly? OrderDate,
    DateOnly ShipDate,
    string? RetailerName,
    IReadOnlyList<WillaphantLinePreviewResponse> Lines);

/// <summary>
/// A single line item from a parsed Willaphant order with its SKU match status.
/// </summary>
/// <param name="Position">1-indexed line position.</param>
/// <param name="Sku">The SKU from the email, if present.</param>
/// <param name="Description">Product description.</param>
/// <param name="Quantity">Ordered quantity.</param>
/// <param name="UnitPrice">Unit price.</param>
/// <param name="MatchedVariantId">The matched ProductVariant.Id if automatically matched, otherwise null.</param>
/// <param name="MatchStatus">Match status: "Matched", or an error message like "No match found for SKU 'ABC123'" or "No SKU provided".</param>
public sealed record WillaphantLinePreviewResponse(
    int Position,
    string? Sku,
    string Description,
    int Quantity,
    decimal UnitPrice,
    Guid? MatchedVariantId,
    string? MatchStatus);
