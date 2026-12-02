using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Sales;

/// <summary>What reconciliation knows about one variant at an Event Location.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="Label">The variant name or SKU, or <see langword="null"/> when it cannot be resolved.</param>
/// <param name="OpeningQuantity">The opening quantity at the Event Location.</param>
/// <param name="Totals">The signed movement totals at the Event Location, from the ledger (or the closed record).</param>
/// <param name="CountedQuantity">The recorded count, or <see langword="null"/> when none exists.</param>
/// <param name="ApprovedVariance">The variance an Owner resolved, or <see langword="null"/> when there is no resolution.</param>
/// <param name="ResolutionReason">The Owner's reason for the resolution.</param>
/// <param name="ResolvedBy">The Owner who approved the resolution.</param>
public sealed record VariantReconciliationFacts(
    Guid VariantId,
    string? Label,
    int OpeningQuantity,
    SignedMovementTotals Totals,
    int? CountedQuantity,
    int? ApprovedVariance,
    string? ResolutionReason,
    Guid? ResolvedBy);

/// <summary>What reconciliation knows about an Event.</summary>
/// <param name="EventId">The Event.</param>
/// <param name="Status">The Event status.</param>
/// <param name="RowVersion">The Event row version.</param>
/// <param name="EventLocationId">The Event Location, or <see langword="null"/> when none exists.</param>
/// <param name="ReconciliationId">The reconciliation record, or <see langword="null"/> before the first count.</param>
/// <param name="Variants">One entry per variant with ledger activity at the Event Location or a recorded count.</param>
public sealed record EventReconciliationFacts(
    Guid EventId,
    EventStatus Status,
    byte[] RowVersion,
    Guid? EventLocationId,
    Guid? ReconciliationId,
    IReadOnlyList<VariantReconciliationFacts> Variants);

/// <summary>One variant's reconciliation values, ready to store.</summary>
public sealed record ReconciliationLineSnapshot
{
    /// <summary>The variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The opening quantity.</summary>
    public required int OpeningQuantity { get; init; }

    /// <summary>The signed movement totals.</summary>
    public required SignedMovementTotals Totals { get; init; }

    /// <summary>The expected ending quantity.</summary>
    public required int ExpectedEndingQuantity { get; init; }

    /// <summary>The counted ending quantity, or <see langword="null"/> when not counted.</summary>
    public int? CountedQuantity { get; init; }

    /// <summary>The variance, or <see langword="null"/> when not counted.</summary>
    public int? Variance { get; init; }
}

/// <summary>A decided ending count to store. It replaces any earlier count and resolution for the variant.</summary>
public sealed record RecordedCount
{
    /// <summary>The Event.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The line values at the time of the count.</summary>
    public required ReconciliationLineSnapshot Line { get; init; }

    /// <summary>The instant of the count.</summary>
    public required DateTimeOffset RecordedAtUtc { get; init; }
}

/// <summary>A decided Owner approval of a variance resolution to store.</summary>
public sealed record VarianceResolutionRecord
{
    /// <summary>The Event.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The nonzero variance being resolved.</summary>
    public required int Variance { get; init; }

    /// <summary>The non-empty reason.</summary>
    public required string Reason { get; init; }

    /// <summary>The approving Owner.</summary>
    public required Guid ApprovedBy { get; init; }

    /// <summary>The instant of the approval.</summary>
    public required DateTimeOffset ApprovedAtUtc { get; init; }
}

/// <summary>A decided closure to store: every variant's final values and the instant of closing.</summary>
public sealed record EventClosureRecord
{
    /// <summary>The Event to close.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The final line for every variant.</summary>
    public required IReadOnlyList<ReconciliationLineSnapshot> Lines { get; init; }

    /// <summary>The instant of closing.</summary>
    public required DateTimeOffset ClosedAtUtc { get; init; }
}

/// <summary>
/// Reads the ledger-derived reconciliation facts of an Event and stores the decided counts, resolutions, and closure.
/// The store makes no business decision. A use case decides, then calls the store inside a transaction it owns.
/// </summary>
public interface IEventReconciliationStore
{
    /// <summary>Reads the reconciliation facts without locking.</summary>
    /// <param name="eventId">The Event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The facts, or <see langword="null"/> when the Event does not exist. A closed Event reports its stored record.
    /// </returns>
    Task<EventReconciliationFacts?> PreviewAsync(Guid eventId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes an update lock on the Event row, then reads the facts. The lock lasts until the caller's transaction ends,
    /// so counts, resolutions, and a closure of one Event queue, and the later command sees the earlier one's result.
    /// </summary>
    /// <param name="eventId">The Event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts, or <see langword="null"/> when the Event does not exist.</returns>
    Task<EventReconciliationFacts?> LockAndReadFactsAsync(Guid eventId, CancellationToken cancellationToken);

    /// <summary>
    /// Stores an ending count, creating the reconciliation record on the first count and clearing any earlier
    /// resolution of the variant.
    /// </summary>
    /// <param name="count">The decided count.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The reconciliation identifier, or <see cref="ErrorCode.NotFound"/> when the variant does not exist.</returns>
    Task<Result<Guid>> RecordCountAsync(RecordedCount count, CancellationToken cancellationToken);

    /// <summary>Stores an Owner-approved resolution on a counted variant.</summary>
    /// <param name="resolution">The decided resolution.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or <see cref="ErrorCode.NotFound"/> when the variant has no count.</returns>
    Task<Result> ApproveVarianceResolutionAsync(VarianceResolutionRecord resolution, CancellationToken cancellationToken);

    /// <summary>
    /// Stores every variant's final line and the reconciliation totals, and sets the Event status to Closed, in one
    /// save guarded by the Event row version.
    /// </summary>
    /// <param name="closure">The decided closure.</param>
    /// <param name="expectedRowVersion">The Event row version read under the lock.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The reconciliation identifier, or <see cref="ErrorCode.StaleVersion"/> when the Event changed.</returns>
    Task<Result<Guid>> CloseEventAsync(
        EventClosureRecord closure,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}
