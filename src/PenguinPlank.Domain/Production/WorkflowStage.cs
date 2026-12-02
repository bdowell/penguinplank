using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>
/// One ordered stage within a <see cref="ProductionWorkflow"/> template, with an expected
/// wait duration.
/// </summary>
/// <remarks>
/// Designed-only in Phase A (design Section 6). A stage belongs to exactly one workflow via
/// <see cref="ProductionWorkflowId"/> and carries its order within that workflow. The
/// expected wait is modeled as whole hours so later phases can compute target dates; no
/// business logic lives here.
/// </remarks>
public class WorkflowStage : Entity
{
    /// <summary>
    /// The <see cref="SequenceOrder"/> of a stage an Owner has omitted from its template. A stage row
    /// can be referenced by a started batch's snapshot and by <c>StageHistory</c>, so an omitted stage
    /// is retired rather than deleted. Retired stages are never listed and never captured in a snapshot.
    /// </summary>
    public const int RetiredSequenceOrder = -1;

    /// <summary>The owning <see cref="ProductionWorkflow"/>. Required.</summary>
    public Guid ProductionWorkflowId { get; set; }

    /// <summary>The stage name (for example, "Glue-up", "Sanding", "Finishing").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The zero-based position of this stage within its workflow.</summary>
    public int SequenceOrder { get; set; }

    /// <summary>The expected wait duration before the stage completes, in whole hours.</summary>
    public int ExpectedWaitHours { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a batch may leave this stage out. An optional stage is offered
    /// when a batch is created and can be unticked for a job that does not need it; a required stage is always
    /// part of every batch started from the workflow.
    /// </summary>
    public bool IsOptional { get; set; }

    /// <summary>Gets a value indicating whether an Owner has omitted this stage from its template.</summary>
    public bool IsRetired => SequenceOrder == RetiredSequenceOrder;
}
