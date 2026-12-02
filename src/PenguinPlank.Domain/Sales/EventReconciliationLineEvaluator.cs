using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Domain.Sales;

/// <summary>
/// Pure evaluation of one variant's reconciliation line from the ledger totals and the recorded count
/// (requirements 12.1 to 12.4).
/// </summary>
/// <remarks>
/// An approved resolution records a Correction movement equal to the variance, so afterwards the expected ending
/// quantity equals the count and the live variance is zero. The line then reports the approved variance and counts as
/// resolved. A resolution stops applying as soon as the live variance is nonzero again, for example when a later sale
/// changes the balance, so a new unexplained difference cannot hide behind an old approval.
/// </remarks>
public static class EventReconciliationLineEvaluator
{
    /// <summary>Evaluates one variant.</summary>
    /// <param name="opening">The opening quantity at the Event Location.</param>
    /// <param name="totals">The signed movement totals at the Event Location.</param>
    /// <param name="counted">The recorded count, or <see langword="null"/> when none exists.</param>
    /// <param name="approvedVariance">The variance an Owner approved a resolution for, or <see langword="null"/> when unresolved.</param>
    /// <returns>The evaluation.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="totals"/> is <see langword="null"/>.</exception>
    public static EventReconciliationLineEvaluation Evaluate(
        int opening,
        SignedMovementTotals totals,
        int? counted,
        int? approvedVariance)
    {
        ArgumentNullException.ThrowIfNull(totals);

        int expected = EventReconciliationPolicy.CalculateExpectedEndingQuantity(opening, totals);
        if (counted is not int countedQuantity)
        {
            return new EventReconciliationLineEvaluation(expected, null, null, false, RequiresCount: expected != 0);
        }

        int liveVariance = EventReconciliationPolicy.CalculateVariance(countedQuantity, expected);
        if (liveVariance == 0 && approvedVariance is int approved && approved != 0)
        {
            return new EventReconciliationLineEvaluation(expected, countedQuantity, approved, true, false);
        }

        return new EventReconciliationLineEvaluation(expected, countedQuantity, liveVariance, false, false);
    }
}
