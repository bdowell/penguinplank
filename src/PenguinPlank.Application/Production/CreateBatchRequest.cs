using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>The inputs for creating a production batch (requirements 3.3, 3.6).</summary>
public sealed record CreateBatchRequest
{
    /// <summary>The workflow template the batch follows.</summary>
    public Guid? WorkflowId { get; init; }

    /// <summary>The target completion date.</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>
    /// The planned start date the target date is compared with. When absent, today's date in the business
    /// timezone is used.
    /// </summary>
    public DateOnly? PlannedStartDate { get; init; }

    /// <summary>The batch priority. A higher number runs sooner.</summary>
    public int? Priority { get; init; }

    /// <summary>The lines of the batch, each a variant and a planned quantity.</summary>
    public IReadOnlyList<BatchLineDraft?>? Lines { get; init; }

    /// <summary>
    /// The optional workflow stages this batch leaves out. <see langword="null"/> or empty includes every stage.
    /// Only stages marked optional in the workflow can be skipped.
    /// </summary>
    public IReadOnlyList<Guid>? SkippedStageIds { get; init; }

    /// <summary>The customer order the batch is made for, or <see langword="null"/> for stock work.</summary>
    public PenguinPlank.Domain.Production.BatchSourceOrder? SourceOrder { get; init; }

    /// <summary>The Event a stock batch is prepared for, or <see langword="null"/>.</summary>
    public Guid? EventId { get; init; }

    /// <summary>Whether the target date was taken from the Event because none was entered; set by the use case.</summary>
    public bool TargetDateFromEvent { get; init; }
}
