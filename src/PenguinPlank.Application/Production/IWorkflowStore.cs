using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Production;

/// <summary>
/// Persists workflow template changes that a use case has already decided. The store makes no business
/// decision.
/// </summary>
public interface IWorkflowStore
{
    /// <summary>Gets the identifiers of a template's stages that have not been omitted.</summary>
    /// <param name="workflowId">The template identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The stage identifiers, or <see langword="null"/> when the template does not exist.</returns>
    Task<IReadOnlyCollection<Guid>?> GetActiveStageIdsAsync(Guid workflowId, CancellationToken cancellationToken);

    /// <summary>Inserts a new template and its stages in one write.</summary>
    /// <param name="record">The decided template.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the template is saved.</returns>
    Task InsertAsync(NewWorkflowRecord record, CancellationToken cancellationToken);

    /// <summary>
    /// Applies a decided edit, requiring the stored row version to equal <paramref name="expectedRowVersion"/>.
    /// </summary>
    /// <param name="record">The decided edit.</param>
    /// <param name="expectedRowVersion">The decoded <c>If-Match</c> token.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// Success; <see cref="ErrorCode.StaleVersion"/> when the template changed since it was read;
    /// <see cref="ErrorCode.NotFound"/> when it does not exist; or <see cref="ErrorCode.Validation"/>
    /// when the record names a stage that is not part of the template.
    /// </returns>
    Task<Result> SaveEditAsync(
        WorkflowEditRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

/// <summary>A decided new template.</summary>
public sealed record NewWorkflowRecord
{
    /// <summary>The new template identifier.</summary>
    public required Guid WorkflowId { get; init; }

    /// <summary>The trimmed template name.</summary>
    public required string Name { get; init; }

    /// <summary>The trimmed description, or <see langword="null"/>.</summary>
    public string? Description { get; init; }

    /// <summary>The creation instant.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The stages in order, each with its pre-assigned identifier.</summary>
    public required IReadOnlyList<WorkflowStageWrite> Stages { get; init; }
}

/// <summary>A decided edit of an existing template.</summary>
public sealed record WorkflowEditRecord
{
    /// <summary>The template being edited.</summary>
    public required Guid WorkflowId { get; init; }

    /// <summary>The trimmed template name.</summary>
    public required string Name { get; init; }

    /// <summary>The trimmed description, or <see langword="null"/>.</summary>
    public string? Description { get; init; }

    /// <summary>Whether the template stays active.</summary>
    public required bool ActiveFlag { get; init; }

    /// <summary>The edit instant.</summary>
    public required DateTimeOffset UpdatedAtUtc { get; init; }

    /// <summary>The surviving stages in order. A stage with <see cref="WorkflowStageWrite.IsNew"/> is inserted.</summary>
    public required IReadOnlyList<WorkflowStageWrite> Stages { get; init; }

    /// <summary>The existing stages to retire because the edit omitted them.</summary>
    public required IReadOnlyList<Guid> RetiredStageIds { get; init; }
}

/// <summary>One stage to write.</summary>
/// <param name="StageId">The stage identifier; assigned in advance for a new stage.</param>
/// <param name="IsNew">Whether the stage is inserted rather than updated.</param>
/// <param name="Name">The trimmed stage name.</param>
/// <param name="SequenceOrder">The zero-based position.</param>
/// <param name="ExpectedWaitHours">The expected wait in whole hours; zero means none.</param>
/// <param name="IsOptional">Whether a batch may leave this stage out.</param>
public sealed record WorkflowStageWrite(
    Guid StageId,
    bool IsNew,
    string Name,
    int SequenceOrder,
    int ExpectedWaitHours,
    bool IsOptional = false);
