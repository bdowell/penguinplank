using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>
/// A concrete packing line for a specific <see cref="Event"/>: the planned vs actual
/// quantity and its check state.
/// </summary>
/// <remarks>
/// Designed-only in Phase A (design Section 6). It is a mutable aggregate. The referenced
/// item link is a designed-only scalar seam (no FK in Phase A).
/// </remarks>
public class EventPackingItem : VersionedEntity
{
    /// <summary>The owning <see cref="Event"/>. Required.</summary>
    public Guid EventId { get; set; }

    /// <summary>The kind of thing referenced (for example, "Product", "Consumable", "Equipment").</summary>
    public string ReferenceType { get; set; } = string.Empty;

    /// <summary>The referenced entity's id (designed-only scalar seam; no FK in Phase A).</summary>
    public Guid? ReferenceId { get; set; }

    /// <summary>
    /// The <see cref="PenguinPlank.Domain.Inventory.InventoryAllocation"/> this line draws down when
    /// packed, so packing never deducts stock a second time (Phase B requirement 8.2). Null for
    /// lines with no stock allocation (for example Consumable and Equipment lines).
    /// </summary>
    public Guid? AllocationId { get; set; }

    /// <summary>
    /// The name of a Consumable line, copied from the template (Phase B requirement 6.9). Null for Product and
    /// Equipment lines, whose names come from the record they reference.
    /// </summary>
    public string? DisplayName { get; set; }

    /// <summary>Optional packing instructions, copied from the template item so the plan stands alone.</summary>
    public string? Instructions { get; set; }

    /// <summary>The planned quantity (whole units).</summary>
    public int PlannedQuantity { get; set; }

    /// <summary>The actual packed quantity (whole units).</summary>
    public int ActualQuantity { get; set; }

    /// <summary>Whether the item has been checked/confirmed packed.</summary>
    public bool IsChecked { get; set; }
}
