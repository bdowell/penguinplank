namespace PenguinPlank.Web.Operations;

/// <summary>An open batch line placed on the workshop board.</summary>
/// <param name="BatchId">The batch id.</param>
/// <param name="LineId">The line id.</param>
/// <param name="VariantLabel">The variant's SKU and name, or a short id when unknown.</param>
/// <param name="Quantity">The number of units in the line that are still in production.</param>
/// <param name="StageId">The current stage id, or <see langword="null"/> when the line has not started.</param>
/// <param name="StageName">The current stage name.</param>
/// <param name="NextStageId">The stage an advance moves the line to, or <see langword="null"/> at the last stage.</param>
/// <param name="NextStageName">The name of the next stage, or <see langword="null"/> at the last stage.</param>
/// <param name="WaitUntilUtc">The instant the wait period ends, or <see langword="null"/>.</param>
/// <param name="ETag">The line's concurrency token.</param>
/// <param name="Priority">The batch priority.</param>
/// <param name="TargetDate">The batch target date, or <see langword="null"/>.</param>
/// <param name="IsOverdue">Whether the batch is past its target date.</param>
/// <param name="IsDueBeforeNextEvent">Whether the batch is due before the next upcoming Event starts.</param>
/// <param name="IsRework">Whether the line holds units returned for rework.</param>
/// <param name="VariantId">The variant the line makes.</param>
public sealed record BoardLine(
    Guid BatchId,
    Guid LineId,
    string VariantLabel,
    int Quantity,
    Guid? StageId,
    string StageName,
    Guid? NextStageId,
    string? NextStageName,
    DateTimeOffset? WaitUntilUtc,
    string ETag,
    int Priority,
    DateOnly? TargetDate,
    bool IsOverdue,
    bool IsDueBeforeNextEvent,
    bool IsRework,
    Guid VariantId = default);

/// <summary>A stage column on the workshop board.</summary>
/// <param name="StageId">The stage id, or <see langword="null"/> for the not-started column.</param>
/// <param name="Name">The stage name.</param>
/// <param name="Lines">The open lines at this stage.</param>
public sealed record BoardStage(Guid? StageId, string Name, IReadOnlyList<BoardLine> Lines);

/// <summary>The stages of one workflow with the lines currently in them.</summary>
/// <param name="WorkflowId">The workflow id.</param>
/// <param name="Name">The workflow name.</param>
/// <param name="Stages">The stages in sequence order.</param>
public sealed record BoardWorkflow(Guid WorkflowId, string Name, IReadOnlyList<BoardStage> Stages);

/// <summary>An open batch listed with its completion control.</summary>
/// <param name="BatchId">The batch id.</param>
/// <param name="WorkflowId">The workflow id.</param>
/// <param name="WorkflowName">The workflow name.</param>
/// <param name="Status">The batch status label.</param>
/// <param name="Priority">The batch priority.</param>
/// <param name="TargetDate">The target date, or <see langword="null"/>.</param>
/// <param name="PlannedQuantity">The planned quantity.</param>
/// <param name="CompletedQuantity">The quantity completed so far.</param>
/// <param name="IsOverdue">Whether the batch is overdue.</param>
/// <param name="IsDueBeforeNextEvent">Whether the batch is due before the next Event.</param>
/// <param name="OpenLines">The lines that still need a disposition, which are the lines that can be completed.</param>
/// <param name="Stages">
/// The stages this batch follows, in order: its own workflow copy without any skipped optional stages. Stage
/// corrections and rework can only target these stages.
/// </param>
/// <param name="ETag">The batch's concurrency token, sent when the Owner cancels or deletes it.</param>
/// <param name="CanDelete">Whether nothing has happened to the batch yet, so the Owner can delete it outright.</param>
/// <param name="SourceOrderLabel">The customer order the batch is for, for example "Faire order PVS5XPKGAX", or null for stock work.</param>
/// <param name="SourceOrderId">The stored order the batch is for, when the channel's orders are stored in the app.</param>
/// <param name="SourceOrderChannel">The sales channel of the order, for example "Faire".</param>
/// <param name="Event">The Event this stock batch is prepared for, or <see langword="null"/>.</param>
/// <param name="TargetFromEvent">Whether the target date is the Event's date because no production deadline was entered.</param>
public sealed record BoardBatch(
    Guid BatchId,
    Guid WorkflowId,
    string WorkflowName,
    string? Status,
    int Priority,
    DateOnly? TargetDate,
    int PlannedQuantity,
    int CompletedQuantity,
    bool IsOverdue,
    bool IsDueBeforeNextEvent,
    IReadOnlyList<BoardLine> OpenLines,
    IReadOnlyList<StageOption> Stages,
    string ETag = "",
    bool CanDelete = false,
    string? SourceOrderLabel = null,
    Guid? SourceOrderId = null,
    string? SourceOrderChannel = null,
    BatchEventLink? Event = null,
    bool TargetFromEvent = false);

/// <summary>The Event a stock batch is prepared for.</summary>
/// <param name="EventId">The Event.</param>
/// <param name="Name">The Event name.</param>
/// <param name="Date">The Event's start date in its own timezone.</param>
public sealed record BatchEventLink(Guid EventId, string Name, DateOnly Date);

/// <summary>The workshop board: open work grouped by workflow and stage.</summary>
/// <param name="Workflows">The workflows with their stages.</param>
/// <param name="Batches">The open batches ordered by target date.</param>
public sealed record WorkshopBoardView(IReadOnlyList<BoardWorkflow> Workflows, IReadOnlyList<BoardBatch> Batches)
{
    /// <summary>Gets an empty board.</summary>
    public static WorkshopBoardView Empty { get; } = new([], []);

    /// <summary>Gets the total number of open lines on the board.</summary>
    public int OpenLineCount => Workflows.Sum(workflow => workflow.Stages.Sum(stage => stage.Lines.Count));
}
