using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Wholesale;

/// <summary>An order cataloged from a Faire packing slip, without reserving inventory.</summary>
public sealed class FaireOrder : Entity
{
    public string OrderNumber { get; set; } = string.Empty;
    public DateOnly OrderDate { get; set; }
    public DateOnly ShipDate { get; set; }
}

/// <summary>A slip line with an explicitly reviewed optional catalog mapping.</summary>
public sealed class FaireOrderLine : VersionedEntity
{
    public Guid FaireOrderId { get; set; }
    public int Position { get; set; }
    public string? Sku { get; set; }
    public string Description { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public Guid? VariantId { get; set; }
}
