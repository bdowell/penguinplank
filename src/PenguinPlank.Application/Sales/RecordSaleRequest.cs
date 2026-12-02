namespace PenguinPlank.Application.Sales;

/// <summary>One line of a sale as submitted by a client.</summary>
/// <remarks>
/// Price, discount, and tax are nullable so a missing value reaches the use case and is refused there as a validation
/// failure, instead of silently becoming zero (requirement 9.1).
/// </remarks>
public sealed record SaleLineRequest
{
    /// <summary>The variant sold. Required and non-empty.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The piece sold. Required for a serialized variant and absent for a quantity-tracked one.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The positive whole-unit quantity sold.</summary>
    public required int Quantity { get; init; }

    /// <summary>The unit price in USD. Required.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>The discount applied to the whole line in USD. Required; zero means none.</summary>
    public decimal? LineDiscount { get; init; }

    /// <summary>The tax charged on the line in USD. Required; zero means none.</summary>
    public decimal? Tax { get; init; }
}

/// <summary>The inputs of a record-sale command.</summary>
public sealed record RecordSaleRequest
{
    /// <summary>The sale date, anchored at the start of the local day. The default value counts as missing.</summary>
    public required DateTimeOffset SaleDate { get; init; }

    /// <summary>The sales channel. Required.</summary>
    public string? Channel { get; init; }

    /// <summary>The Event the sale took place at. When named, stock comes from that Event's Location.</summary>
    public Guid? EventId { get; init; }

    /// <summary>The Location to sell from. Required when no Event is named and ignored when one is.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>An optional external reference, for example a marketplace order number.</summary>
    public string? ExternalReference { get; init; }

    /// <summary>An optional reference to the contact the sale is attributed to.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The payment method name, <c>Cash</c> or <c>Card</c>. Optional; any other text is refused.</summary>
    public string? PaymentMethod { get; init; }

    /// <summary>The lines sold. Must hold at least one line.</summary>
    public required IReadOnlyList<SaleLineRequest> Lines { get; init; }
}
