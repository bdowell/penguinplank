using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;

namespace PenguinPlank.Application.Sales;

/// <summary>
/// One variant's reconciliation line. It carries quantities and variance only, with no cost or profit field, so Staff
/// and Owner see the same shape (requirement 12.14).
/// </summary>
public sealed record EventReconciliationLineView
{
    /// <summary>The variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The variant name or SKU, or <see langword="null"/> when it cannot be resolved.</summary>
    public string? Label { get; init; }

    /// <summary>The opening quantity at the Event Location.</summary>
    public required int OpeningQuantity { get; init; }

    /// <summary>Signed receipts at the Event Location.</summary>
    public required int Receipts { get; init; }

    /// <summary>Signed transfers into the Event Location.</summary>
    public required int TransfersIn { get; init; }

    /// <summary>Signed returns restocked at the Event Location.</summary>
    public required int RestockedReturns { get; init; }

    /// <summary>Signed sales (negative).</summary>
    public required int Sales { get; init; }

    /// <summary>Signed transfers out of the Event Location (negative).</summary>
    public required int TransfersOut { get; init; }

    /// <summary>Signed donations (negative).</summary>
    public required int Donations { get; init; }

    /// <summary>Signed damage write-offs (negative).</summary>
    public required int Damage { get; init; }

    /// <summary>Signed corrections, including approved variance resolutions.</summary>
    public required int Corrections { get; init; }

    /// <summary>The expected ending quantity.</summary>
    public required int ExpectedEndingQuantity { get; init; }

    /// <summary>The counted ending quantity, or <see langword="null"/> when not counted.</summary>
    public int? CountedQuantity { get; init; }

    /// <summary>The variance, or <see langword="null"/> when not counted.</summary>
    public int? Variance { get; init; }

    /// <summary>Whether the nonzero variance has an Owner-approved resolution.</summary>
    public required bool IsResolved { get; init; }

    /// <summary>Whether a count is still needed before the Event can close.</summary>
    public required bool RequiresCount { get; init; }

    /// <summary>The Owner's reason for the resolution, when resolved.</summary>
    public string? ResolutionReason { get; init; }
}

/// <summary>An Event's reconciliation: per-variant lines and the stock still held at the Event Location.</summary>
public sealed record EventReconciliationView
{
    /// <summary>The Event.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event status.</summary>
    public required EventStatus Status { get; init; }

    /// <summary>The Event row version, used as the response <c>ETag</c>.</summary>
    public required byte[] RowVersion { get; init; }

    /// <summary>The reconciliation record, or <see langword="null"/> before the first count.</summary>
    public Guid? ReconciliationId { get; init; }

    /// <summary>The per-variant lines ordered by label, then variant.</summary>
    public required IReadOnlyList<EventReconciliationLineView> Lines { get; init; }

    /// <summary>The quantities still held at the Event Location, to return or dispose of. Closing never changes them.</summary>
    public required IReadOnlyList<EventStockLine> RemainingStock { get; init; }

    /// <summary>Whether the Event is in progress and the close gate passes: every expected quantity is counted and every nonzero variance is resolved.</summary>
    public required bool CanClose { get; init; }
}

/// <summary>Turns reconciliation facts into evaluations, store snapshots, and views. All members are pure.</summary>
internal static class EventReconciliationEvaluation
{
    /// <summary>Evaluates one variant.</summary>
    public static EventReconciliationLineEvaluation Evaluate(VariantReconciliationFacts facts) =>
        EventReconciliationLineEvaluator.Evaluate(
            facts.OpeningQuantity,
            facts.Totals,
            facts.CountedQuantity,
            facts.ResolutionReason is null ? null : facts.ApprovedVariance);

    /// <summary>Builds the values to store for one variant.</summary>
    public static ReconciliationLineSnapshot ToSnapshot(VariantReconciliationFacts facts, EventReconciliationLineEvaluation evaluation) =>
        new()
        {
            VariantId = facts.VariantId,
            OpeningQuantity = facts.OpeningQuantity,
            Totals = facts.Totals,
            ExpectedEndingQuantity = evaluation.ExpectedEndingQuantity,
            CountedQuantity = evaluation.CountedQuantity,
            Variance = evaluation.Variance,
        };

    /// <summary>
    /// Checks the close gate for every variant: each expected quantity is counted, and each nonzero variance has an
    /// approved resolution. The actor is not considered here.
    /// </summary>
    public static Result ValidateGate(IReadOnlyDictionary<Guid, EventReconciliationLineEvaluation> evaluations)
    {
        if (evaluations.Values.Any(evaluation => evaluation.RequiresCount))
        {
            return Result.Failure(
                ErrorCode.VarianceUnresolved,
                "Every variant with expected stock needs an ending count before the Event can close.");
        }

        return EventReconciliationPolicy.ValidateCloseAllowed(
            evaluations.ToDictionary(
                pair => pair.Key,
                pair => (pair.Value.Variance ?? 0, pair.Value.IsResolved)));
    }

    /// <summary>Builds the response view.</summary>
    public static EventReconciliationView ToView(
        EventReconciliationFacts facts,
        IReadOnlyList<EventStockLine> remainingStock)
    {
        List<EventReconciliationLineView> lines = [];
        Dictionary<Guid, EventReconciliationLineEvaluation> evaluations = [];
        foreach (VariantReconciliationFacts variant in facts.Variants)
        {
            EventReconciliationLineEvaluation evaluation = Evaluate(variant);
            evaluations[variant.VariantId] = evaluation;
            lines.Add(new EventReconciliationLineView
            {
                VariantId = variant.VariantId,
                Label = variant.Label,
                OpeningQuantity = variant.OpeningQuantity,
                Receipts = variant.Totals.Receipts,
                TransfersIn = variant.Totals.TransfersIn,
                RestockedReturns = variant.Totals.RestockedReturns,
                Sales = variant.Totals.Sales,
                TransfersOut = variant.Totals.TransfersOut,
                Donations = variant.Totals.Donations,
                Damage = variant.Totals.Damage,
                Corrections = variant.Totals.Corrections,
                ExpectedEndingQuantity = evaluation.ExpectedEndingQuantity,
                CountedQuantity = evaluation.CountedQuantity,
                Variance = evaluation.Variance,
                IsResolved = evaluation.IsResolved,
                RequiresCount = evaluation.RequiresCount,
                ResolutionReason = evaluation.IsResolved ? variant.ResolutionReason : null,
            });
        }

        return new EventReconciliationView
        {
            EventId = facts.EventId,
            Status = facts.Status,
            RowVersion = facts.RowVersion,
            ReconciliationId = facts.ReconciliationId,
            Lines =
            [
                .. lines
                    .OrderBy(line => line.Label, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(line => line.VariantId),
            ],
            RemainingStock = remainingStock,
            CanClose = facts.Status == EventStatus.InProgress && ValidateGate(evaluations).IsSuccess,
        };
    }
}
