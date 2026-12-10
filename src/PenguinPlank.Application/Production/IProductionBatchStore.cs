using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>
/// Reads what a batch start needs and persists a batch the use case has already decided. The store makes no
/// business decision.
/// </summary>
public interface IProductionBatchStore
{
    /// <summary>Loads a workflow template and all of its stages for a batch start.</summary>
    /// <param name="workflowId">The template identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The template and its stages, or <see langword="null"/> when it does not exist.</returns>
    Task<WorkflowForStart?> GetWorkflowForStartAsync(Guid workflowId, CancellationToken cancellationToken);

    /// <summary>Looks up whether each variant exists and is active.</summary>
    /// <param name="variantIds">The variant identifiers.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The active flag of each variant that exists. An unknown variant has no entry.</returns>
    Task<IReadOnlyDictionary<Guid, bool>> GetVariantActiveFlagsAsync(
        IReadOnlyCollection<Guid> variantIds,
        CancellationToken cancellationToken);

    /// <summary>Inserts a batch and its lines in one write.</summary>
    /// <param name="record">The decided batch.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the batch is saved.</returns>
    Task CreateBatchAsync(NewBatchRecord record, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the order's batch lock for the rest of the current transaction, then reads which products already have a
    /// batch in progress for that order. Holding the lock until the new batch is saved stops two requests for the same
    /// order from both passing the check. Must run inside a transaction.
    /// </summary>
    /// <param name="orderId">The stored order.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The variants on batches for the order whose status is not completed or canceled.</returns>
    Task<IReadOnlySet<Guid>> LockAndReadInProgressOrderVariantsAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Reads an Event a stock batch can be prepared for.</summary>
    /// <param name="eventId">The Event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Event, or <see langword="null"/> when it does not exist.</returns>
    Task<BatchEventFacts?> GetEventAsync(Guid eventId, CancellationToken cancellationToken);
}

/// <summary>A workflow template with all of its stages, retired ones included.</summary>
/// <param name="Workflow">The template.</param>
/// <param name="Stages">The template's stages.</param>
public sealed record WorkflowForStart(ProductionWorkflow Workflow, IReadOnlyList<WorkflowStage> Stages);

/// <summary>A decided new batch.</summary>
public sealed record NewBatchRecord
{
    /// <summary>The new batch identifier.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The workflow template the batch follows.</summary>
    public required Guid WorkflowId { get; init; }

    /// <summary>
    /// The variant of the first line. A batch can hold several variants, so this is only the representative
    /// value for the batch row's required variant column; the lines hold the real variants.
    /// </summary>
    public required Guid RepresentativeVariantId { get; init; }

    /// <summary>The sum of the line quantities.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The batch priority.</summary>
    public required int Priority { get; init; }


    /// <summary>The target date, anchored at the start of the local day.</summary>
    public required DateTimeOffset TargetDate { get; init; }

    /// <summary>The initial batch status.</summary>
    public required string Status { get; init; }

    /// <summary>The serialized workflow snapshot captured at start.</summary>
    public required string WorkflowSnapshot { get; init; }

    /// <summary>The creation instant.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The lines of the batch.</summary>
    public required IReadOnlyList<NewBatchLineRecord> Lines { get; init; }

    /// <summary>The customer order the batch is made for, if any.</summary>
    public PenguinPlank.Domain.Production.BatchSourceOrder? SourceOrder { get; init; }

    /// <summary>Gets who created the batch, recorded on the attachment versions it is given.</summary>
    public Guid? CreatedByUserId { get; init; }
    /// <summary>The Event a stock batch is prepared for, if any.</summary>
    public Guid? EventId { get; init; }

    /// <summary>Whether the target date is the Event's date because no deadline was entered.</summary>
    public bool TargetDateFromEvent { get; init; }
}

/// <summary>One decided line of a new batch.</summary>
/// <param name="LineId">The new line identifier.</param>
/// <param name="VariantId">The variant produced.</param>
/// <param name="PlannedQuantity">The planned whole quantity.</param>
/// <param name="InitialStageId">The first stage of the batch's snapshot.</param>
public sealed record NewBatchLineRecord(Guid LineId, Guid VariantId, int PlannedQuantity, Guid InitialStageId);
