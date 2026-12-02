namespace PenguinPlank.Domain.Sales;

/// <summary>The reconciliation outcome for one variant at an Event Location.</summary>
/// <param name="ExpectedEndingQuantity">Opening plus the signed movement totals, including approved corrections.</param>
/// <param name="CountedQuantity">The counted ending quantity, or <see langword="null"/> when not counted.</param>
/// <param name="Variance">
/// Counted minus expected, or <see langword="null"/> when not counted. For a resolved line it is the variance the Owner
/// approved, because the approved correction has already moved the expected quantity to the counted one.
/// </param>
/// <param name="IsResolved">Whether a nonzero variance has a current Owner-approved resolution.</param>
/// <param name="RequiresCount">Whether stock is expected but no count was recorded, so the variance is unknown.</param>
public sealed record EventReconciliationLineEvaluation(
    int ExpectedEndingQuantity,
    int? CountedQuantity,
    int? Variance,
    bool IsResolved,
    bool RequiresCount)
{
    /// <summary>Whether the line has a known, nonzero variance.</summary>
    public bool HasNonzeroVariance => Variance is int variance && variance != 0;
}
