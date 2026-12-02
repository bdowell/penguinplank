using System.Text.Json.Serialization;

namespace PenguinPlank.Contracts.Sales;

/// <summary>One line of a record-sale request.</summary>
public sealed record SaleLineContract
{
    /// <summary>The variant sold. Required.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>The piece sold. Required for a serialized variant, whose quantity is 1.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The positive whole-unit quantity sold. Required.</summary>
    public int? Quantity { get; init; }

    /// <summary>The unit price in USD. Required.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>The discount applied to the whole line in USD. Required; send 0 for none.</summary>
    public decimal? LineDiscount { get; init; }

    /// <summary>The tax charged on the line in USD. Required; send 0 for none.</summary>
    public decimal? Tax { get; init; }
}

/// <summary>
/// The request body for recording a sale with <c>POST /api/v1/sales</c>. The request needs an
/// <c>Idempotency-Key</c> header, which does not travel in the body.
/// </summary>
public sealed record SaleContract
{
    /// <summary>The local sale date. Required.</summary>
    public DateOnly? SaleDate { get; init; }

    /// <summary>The sales channel, for example <c>Event</c>. Required.</summary>
    public string? Channel { get; init; }

    /// <summary>The Event the sale took place at. When named, stock comes from that Event's Location.</summary>
    public Guid? EventId { get; init; }

    /// <summary>The Location to sell from. Required when no Event is named.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>An optional external reference, for example a marketplace order number.</summary>
    public string? ExternalReference { get; init; }

    /// <summary>An optional reference to the contact the sale is attributed to.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The payment method, <c>Cash</c> or <c>Card</c>. Optional. Card details are never accepted or stored.</summary>
    public string? PaymentMethod { get; init; }

    /// <summary>The lines sold. Required, at least one.</summary>
    public IReadOnlyList<SaleLineContract>? Lines { get; init; }
}

/// <summary>One line of a recorded sale.</summary>
public sealed record SaleLineResponse
{
    /// <summary>The sale line identifier.</summary>
    public required Guid SaleLineId { get; init; }

    /// <summary>The variant sold.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The piece sold, for a serialized variant.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The whole-unit quantity sold.</summary>
    public required int Quantity { get; init; }

    /// <summary>The unit price in USD.</summary>
    public required decimal UnitPrice { get; init; }

    /// <summary>The line discount in USD.</summary>
    public required decimal LineDiscount { get; init; }

    /// <summary>The recognized unit cost. Owner only, and omitted while cost is unknown.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CostSnapshot { get; init; }
}

/// <summary>
/// The transport shape of a recorded sale. Prices, discounts, and tax are shown to Staff and Owner. The cost property
/// is present only for an Owner and only once a cost is known. No margin or profit field exists (requirements 9.13,
/// 9.14, 15.2).
/// </summary>
public sealed record SaleResponse
{
    /// <summary>The sale identifier.</summary>
    public required Guid SaleId { get; init; }

    /// <summary>The sales channel.</summary>
    public required string Channel { get; init; }

    /// <summary>The Event the sale took place at, if any.</summary>
    public Guid? EventId { get; init; }

    /// <summary>The Location the stock was consumed from.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The external reference, if any.</summary>
    public string? ExternalReference { get; init; }

    /// <summary>The contact reference, if any.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The local sale date.</summary>
    public required DateOnly SaleDate { get; init; }

    /// <summary>The subtotal before discounts and tax in USD.</summary>
    public required decimal Subtotal { get; init; }

    /// <summary>The total discount in USD.</summary>
    public required decimal DiscountTotal { get; init; }

    /// <summary>The tax charged in USD.</summary>
    public required decimal TaxTotal { get; init; }

    /// <summary>The processing fees in USD.</summary>
    public required decimal FeeTotal { get; init; }

    /// <summary>The grand total collected in USD.</summary>
    public required decimal GrandTotal { get; init; }

    /// <summary>The payment method, <c>Cash</c> or <c>Card</c>, when one was recorded.</summary>
    public string? PaymentMethod { get; init; }

    /// <summary>The identifier of the Sale movement in the stock ledger.</summary>
    public Guid? MovementId { get; init; }

    /// <summary>The recognized cost of goods. Owner only, and omitted while cost is unknown.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CostSnapshot { get; init; }

    /// <summary>The instant the sale was recorded.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The lines of the sale.</summary>
    public required IReadOnlyList<SaleLineResponse> Lines { get; init; }
}

/// <summary>
/// The request body for recording a return with <c>POST /api/v1/sales/{id}/returns</c>. The request needs an
/// <c>Idempotency-Key</c> header, which does not travel in the body.
/// </summary>
public sealed record SaleReturnContract
{
    /// <summary>The original sale line being returned. Required.</summary>
    public Guid? SaleLineId { get; init; }

    /// <summary>The positive whole-unit quantity returned. Required.</summary>
    public int? Quantity { get; init; }

    /// <summary>The refund for the line in USD. Required; send 0 for none.</summary>
    public decimal? RefundAmount { get; init; }

    /// <summary>The disposition: <c>Restock</c>, <c>Quarantine</c>, or <c>Scrap</c>. Required.</summary>
    public string? Disposition { get; init; }

    /// <summary>The Workshop or Event Location a Restock goes to. Required for Restock and refused otherwise.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The reason. Required for Scrap and optional otherwise.</summary>
    public string? Reason { get; init; }
}

/// <summary>
/// The transport shape of a recorded return. It carries no cost, margin, or profit field for any role (requirements
/// 9.14, 15.2).
/// </summary>
public sealed record SaleReturnResponse
{
    /// <summary>The return identifier.</summary>
    public required Guid ReturnId { get; init; }

    /// <summary>The sale returned against.</summary>
    public required Guid SaleId { get; init; }

    /// <summary>The original sale line.</summary>
    public required Guid SaleLineId { get; init; }

    /// <summary>The local return date.</summary>
    public required DateOnly ReturnDate { get; init; }

    /// <summary>The whole-unit quantity returned.</summary>
    public required int Quantity { get; init; }

    /// <summary>The refund in USD.</summary>
    public required decimal RefundAmount { get; init; }

    /// <summary>The disposition: <c>Restock</c>, <c>Quarantine</c>, or <c>Scrap</c>.</summary>
    public required string Disposition { get; init; }

    /// <summary>The Location that received the stock. Omitted for a Scrap.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? LocationId { get; init; }

    /// <summary>The reason, when one was recorded.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; init; }

    /// <summary>The Return movement in the stock ledger. Omitted for a Scrap, which moves no stock.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? MovementId { get; init; }

    /// <summary>The instant the return was recorded.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>
/// The optional request body for reversing a sale with <c>POST /api/v1/sales/{id}/reversal</c>. The request needs an
/// <c>Idempotency-Key</c> header, which does not travel in the body.
/// </summary>
public sealed record SaleReversalContract
{
    /// <summary>The reason for the reversal. Optional, at most 1000 characters.</summary>
    public string? Reason { get; init; }
}

/// <summary>One quantity put back by a sale reversal.</summary>
public sealed record SaleReversalLineResponse
{
    /// <summary>The variant restored.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The piece restored, for a serialized variant.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? PieceId { get; init; }

    /// <summary>The whole-unit quantity restored.</summary>
    public required int Quantity { get; init; }
}

/// <summary>
/// The transport shape of a recorded sale reversal. It carries no cost, margin, or profit field (requirements 9.14,
/// 15.2).
/// </summary>
public sealed record SaleReversalResponse
{
    /// <summary>The identifier of the reversal sale.</summary>
    public required Guid ReversalId { get; init; }

    /// <summary>The original sale that was reversed.</summary>
    public required Guid SaleId { get; init; }

    /// <summary>The local reversal date.</summary>
    public required DateOnly ReversalDate { get; init; }

    /// <summary>The money taken back in USD, zero or negative.</summary>
    public required decimal Amount { get; init; }

    /// <summary>The Location the stock went back to. Omitted when nothing was left to compensate.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? LocationId { get; init; }

    /// <summary>The reason, when one was recorded.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; init; }

    /// <summary>The compensating Return movement. Omitted when nothing was left to compensate.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? MovementId { get; init; }

    /// <summary>The instant the reversal was recorded.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The quantities put back. Empty when every line had already been returned.</summary>
    public required IReadOnlyList<SaleReversalLineResponse> Lines { get; init; }
}
