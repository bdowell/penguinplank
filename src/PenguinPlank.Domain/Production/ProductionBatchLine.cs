using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>
/// One line of a <see cref="ProductionBatch"/>, representing a tracked unit (or sublot) of
/// work moving through the workflow stages.
/// </summary>
/// <remarks>
/// Designed-only in Phase A (design Section 6). A batch line is the target of the Catalog
/// <c>ProductPiece.ProductionBatchLineId</c> seam: in Phase A that remains a documented
/// nullable scalar on the Catalog side (no FK) so the Catalog entity is not modified; the FK
/// is wired additively when Production is implemented. The line is a mutable aggregate.
/// </remarks>
public class ProductionBatchLine : VersionedEntity
{
    /// <summary>The owning <see cref="ProductionBatch"/>. Required.</summary>
    public Guid ProductionBatchId { get; set; }

    /// <summary>
    /// The variant this line produces (requirement 3.3). A plain scalar with no FK, like
    /// <see cref="ProductionBatch.VariantId"/>: creation checks the variant is active, and history stays
    /// readable if the variant is later archived. Rows written before this column existed hold
    /// <see cref="Guid.Empty"/>.
    /// </summary>
    public Guid VariantId { get; set; }

    /// <summary>The planned quantity for this line (whole units).</summary>
    public int PlannedQuantity { get; set; }

    /// <summary>The completed quantity for this line (whole units).</summary>
    public int CompletedQuantity { get; set; }

    /// <summary>The <see cref="WorkflowStage"/> this line currently sits at, if any.</summary>
    public Guid? CurrentStageId { get; set; }

    /// <summary>The disposition of the line (for example, "InProgress", "Completed", "Scrapped").</summary>
    public string? Disposition { get; set; }

    /// <summary>The parent line when this line is a sublot produced by a split (requirement 4.4).</summary>
    public Guid? ParentBatchLineId { get; set; }

    /// <summary>
    /// The instant before which the line must not leave a waiting stage, such as drying or
    /// curing (requirement 4.7). Null when no wait applies.
    /// </summary>
    public DateTimeOffset? WaitUntilUtc { get; set; }

    /// <summary>
    /// The quantity dispositioned as Rework at completion (requirement 5.14). It is never stock: it returns to a
    /// stage of the workflow snapshot.
    /// </summary>
    public int ReworkQuantity { get; set; }

    /// <summary>The quantity dispositioned as Scrap at completion (requirements 5.8, 5.14).</summary>
    public int ScrapQuantity { get; set; }

    /// <summary>The reason recorded for the scrapped quantity. Null when nothing was scrapped.</summary>
    public string? ScrapReason { get; set; }

    /// <summary>The user who recorded the scrap. Null when nothing was scrapped.</summary>
    public Guid? ScrapRecordedByUserId { get; set; }

    /// <summary>The instant the scrap was recorded. Null when nothing was scrapped.</summary>
    public DateTimeOffset? ScrapRecordedAtUtc { get; set; }
}
