using PenguinPlank.Contracts.Markets;

namespace PenguinPlank.Web.Markets;

/// <summary>A user request to pack a product line. Packing transfers stock to the Event location.</summary>
/// <param name="Item">The product line.</param>
/// <param name="Quantity">The units to pack and transfer.</param>
/// <param name="PieceIds">The serialized pieces to pack; empty for a quantity-tracked variant.</param>
public sealed record PackRequest(EventPackingItemResponse Item, int Quantity, IReadOnlyList<Guid> PieceIds)
{
    /// <summary>Builds the signature that identifies this command for idempotency-key reuse.</summary>
    /// <returns>A stable text form of the request.</returns>
    public string Signature() =>
        $"pack:{Item.ItemId:N}:{Quantity}:{string.Join(',', PieceIds.Select(id => id.ToString("N")).Order(StringComparer.Ordinal))}";
}

/// <summary>A user request to record a checklist state. It never moves stock.</summary>
/// <param name="Item">The packing line.</param>
/// <param name="IsChecked">The requested checked state.</param>
/// <param name="PackedQuantity">The packed count to record, for a consumable line only.</param>
public sealed record CheckRequest(EventPackingItemResponse Item, bool IsChecked, int? PackedQuantity)
{
    /// <summary>Builds the signature that identifies this command for idempotency-key reuse.</summary>
    /// <returns>A stable text form of the request.</returns>
    public string Signature() => $"check:{Item.ItemId:N}:{IsChecked}:{PackedQuantity}";
}
