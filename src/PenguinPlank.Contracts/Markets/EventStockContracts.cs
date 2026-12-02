namespace PenguinPlank.Contracts.Markets;

/// <summary>
/// The request body for packing a product line with <c>POST /api/v1/packing-items/{id}/pack</c>. The request needs an
/// <c>Idempotency-Key</c> header, which does not travel in the body.
/// </summary>
public sealed record PackItemContract
{
    /// <summary>The positive whole-unit quantity to pack. Required.</summary>
    public int? Quantity { get; init; }

    /// <summary>The pieces to pack. Required for a serialized variant (one per unit) and omitted otherwise.</summary>
    public IReadOnlyList<Guid>? PieceIds { get; init; }
}

/// <summary>The response to a pack or return-stock command.</summary>
public sealed record StockTransferResponse
{
    /// <summary>The identifier of the Transfer movement the command recorded.</summary>
    public required Guid MovementId { get; init; }
}

/// <summary>
/// The request body for recording a checklist state with <c>POST /api/v1/packing-items/{id}/check</c>. The request
/// needs an <c>If-Match</c> header carrying the item's current ETag.
/// </summary>
public sealed record CheckPackingItemContract
{
    /// <summary>The new checklist state. Required.</summary>
    public bool? IsChecked { get; init; }

    /// <summary>The packed quantity of a Consumable line. Not accepted for a product or equipment line.</summary>
    public int? PackedQuantity { get; init; }
}

/// <summary>One line of a return-stock request.</summary>
public sealed record ReturnStockLineContract
{
    /// <summary>The variant to return. Required.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>The piece to return. Required for a serialized variant, whose quantity is 1.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The positive whole-unit quantity to return. Required; it may be less than what the Event holds.</summary>
    public int? Quantity { get; init; }
}

/// <summary>
/// The request body for returning stock with <c>POST /api/v1/events/{id}/return-stock</c>. The request needs an
/// <c>Idempotency-Key</c> header.
/// </summary>
public sealed record ReturnStockContract
{
    /// <summary>The lines to return from the Event Location to the Workshop Location. Required.</summary>
    public IReadOnlyList<ReturnStockLineContract>? Lines { get; init; }
}

/// <summary>Stock still held at an Event Location.</summary>
public sealed record StockToReturnResponse
{
    /// <summary>The variant held.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The variant's name or SKU.</summary>
    public string? Label { get; init; }

    /// <summary>The whole-unit quantity held.</summary>
    public required int Quantity { get; init; }

    /// <summary>The pieces held, for a serialized variant. Empty otherwise.</summary>
    public required IReadOnlyList<Guid> PieceIds { get; init; }
}

/// <summary>
/// The response to <c>POST /api/v1/events/{id}/cancel</c>. When <see cref="IsCanceled"/> is false, the Event's
/// allocations are released and the listed stock must be returned before the cancel is repeated.
/// </summary>
public sealed record CancelEventResponse
{
    /// <summary>The Event the command addressed.</summary>
    public required Guid EventId { get; init; }

    /// <summary>Whether the Event reached its final Canceled status.</summary>
    public required bool IsCanceled { get; init; }

    /// <summary>The stock still held at the Event Location. Empty once the Event is canceled.</summary>
    public required IReadOnlyList<StockToReturnResponse> StockToReturn { get; init; }
}
