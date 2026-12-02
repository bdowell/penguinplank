using PenguinPlank.Application.Common;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The filter and paging intent for listing <see cref="InventoryMovementView"/> read models
/// (requirement 2.12).
/// </summary>
/// <remarks>Null filter members mean "no restriction". The date range is inclusive of <see cref="FromDate"/> and exclusive of <see cref="ToDate"/>.</remarks>
public sealed record InventoryMovementQuery
{
    /// <summary>Restricts results to movements with a line for this variant, when supplied.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>Restricts results to movements whose source or destination is this Location, when supplied.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>Restricts results to one movement type, when supplied.</summary>
    public MovementType? MovementType { get; init; }

    /// <summary>The earliest movement date to include, when supplied.</summary>
    public DateTimeOffset? FromDate { get; init; }

    /// <summary>The movement date before which results are included, when supplied.</summary>
    public DateTimeOffset? ToDate { get; init; }

    /// <summary>The paging and stable-sort intent. Defaults to the first page at the default size.</summary>
    public PageRequest Page { get; init; } = PageRequest.Default;
}
