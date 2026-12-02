using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Sales;

/// <summary>
/// One variant's reconciliation row for an <see cref="EventReconciliation"/>: opening quantity,
/// signed movement totals, expected and counted ending quantity, variance, and its resolution.
/// </summary>
/// <remarks>
/// Phase B additive child of the header-only Phase A <see cref="EventReconciliation"/>
/// (requirements 12.1 and 12.7). All quantities are whole units. Movement totals are signed:
/// inflows are positive and outflows are negative, so the expected ending quantity is the opening
/// quantity plus the sum of the totals. One row exists per reconciliation and variant.
/// </remarks>
public class EventReconciliationLine : VersionedEntity
{
    /// <summary>The owning <see cref="EventReconciliation"/>. Required.</summary>
    public Guid EventReconciliationId { get; set; }

    /// <summary>The reconciled product variant. Required.</summary>
    public Guid VariantId { get; set; }

    /// <summary>The quantity at the Event Location when the event opened (whole units).</summary>
    public int OpeningQuantity { get; set; }

    /// <summary>Signed total of receipt movements at the Event Location.</summary>
    public int ReceiptsQuantity { get; set; }

    /// <summary>Signed total of transfers into the Event Location.</summary>
    public int TransfersInQuantity { get; set; }

    /// <summary>Signed total of returned stock restocked at the Event Location.</summary>
    public int RestockedReturnsQuantity { get; set; }

    /// <summary>Signed total of sales (negative) at the Event Location.</summary>
    public int SalesQuantity { get; set; }

    /// <summary>Signed total of transfers out of the Event Location (negative).</summary>
    public int TransfersOutQuantity { get; set; }

    /// <summary>Signed total of donations (negative) at the Event Location.</summary>
    public int DonationsQuantity { get; set; }

    /// <summary>Signed total of damage write-offs (negative) at the Event Location.</summary>
    public int DamageQuantity { get; set; }

    /// <summary>Signed total of correction movements at the Event Location.</summary>
    public int CorrectionsQuantity { get; set; }

    /// <summary>The expected ending quantity: opening plus the signed movement totals.</summary>
    public int ExpectedEndingQuantity { get; set; }

    /// <summary>The counted ending quantity. Null until the variant has been counted.</summary>
    public int? CountedQuantity { get; set; }

    /// <summary>Counted minus expected ending quantity. Null until the variant has been counted.</summary>
    public int? Variance { get; set; }

    /// <summary>The Owner-supplied reason approving the variance. Null while unresolved.</summary>
    public string? VarianceResolutionReason { get; set; }

    /// <summary>The user who approved the variance resolution. Null while unresolved.</summary>
    public Guid? VarianceResolvedBy { get; set; }
}
