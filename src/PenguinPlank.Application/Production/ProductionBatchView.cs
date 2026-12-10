namespace PenguinPlank.Application.Production;

/// <summary>
/// A production batch read model for list rows. It carries no cost, margin, or fee field, so it is safe for
/// Staff (requirement 15.2).
/// </summary>
public record ProductionBatchView
{
    /// <summary>The batch identifier.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The workflow template the batch follows.</summary>
    public required Guid WorkflowId { get; init; }

    /// <summary>The batch status label.</summary>
    public string? Status { get; init; }

    /// <summary>The batch priority. A higher number runs sooner.</summary>
    public required int Priority { get; init; }

    /// <summary>The local target completion date, or <see langword="null"/> when none is recorded.</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>The planned quantity across all lines.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The accepted quantity across all lines. It is zero until the batch completes.</summary>
    public required int CompletedQuantity { get; init; }

    /// <summary>The instant the batch was created.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The batch's row version as a quoted strong ETag.</summary>
    public required string ETagToken { get; init; }

    /// <summary>The customer order the batch was made for, if any.</summary>
    public PenguinPlank.Domain.Production.BatchSourceOrder? SourceOrder { get; init; }

    /// <summary>The Event this stock batch is prepared for, if any.</summary>
    public PenguinPlank.Domain.Production.BatchEventFacts? Event { get; init; }

    /// <summary>Whether the target date is the linked Event's date because no production deadline was entered.</summary>
    public bool TargetDateFromEvent { get; init; }

    /// <summary>The variant the batch makes (its first line's variant).</summary>
    public Guid VariantId { get; init; }
}

/// <summary>A production batch with its lines and sublots, including the quantities of a completed batch.</summary>
public sealed record ProductionBatchDetailView : ProductionBatchView
{
    /// <summary>
    /// The stages this batch follows, in order: the workflow copy taken when the batch was created, without any
    /// optional stages skipped for this job. Later edits to the workflow do not change it.
    /// </summary>
    public IReadOnlyList<BatchStageView> Stages { get; init; } = [];

    /// <summary>Gets a value indicating whether the Owner can still permanently delete the batch (nothing has happened to it yet).</summary>
    public bool CanDelete { get; init; }

    /// <summary>Gets why the batch was canceled, or <see langword="null"/> when it was not canceled.</summary>
    public string? CancelReason { get; init; }

    /// <summary>Gets when the batch was canceled, or <see langword="null"/> when it was not canceled.</summary>
    public DateTimeOffset? CanceledAtUtc { get; init; }

    /// <summary>
    /// Every line and sublot, oldest first. A sublot names its parent line, and a split parent keeps its planned
    /// quantity while its sublots carry the work (requirement 4.6).
    /// </summary>
    public required IReadOnlyList<ProductionBatchLineView> Lines { get; init; }
}

/// <summary>One line or sublot of a <see cref="ProductionBatchDetailView"/>.</summary>
public sealed record ProductionBatchLineView
{
    /// <summary>The line identifier.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The parent line when this is a sublot, otherwise <see langword="null"/>.</summary>
    public Guid? ParentLineId { get; init; }

    /// <summary>The variant produced.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The planned whole quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The accepted quantity recorded at completion. It is zero until the line is dispositioned.</summary>
    public required int AcceptedQuantity { get; init; }

    /// <summary>The rework quantity recorded at completion. It is never stock (requirement 5.14).</summary>
    public required int ReworkQuantity { get; init; }

    /// <summary>The scrap quantity recorded at completion (requirement 5.14).</summary>
    public required int ScrapQuantity { get; init; }

    /// <summary>The reason recorded for the scrap, or <see langword="null"/> when nothing was scrapped.</summary>
    public string? ScrapReason { get; init; }

    /// <summary>The user who recorded the scrap, or <see langword="null"/> when nothing was scrapped.</summary>
    public Guid? ScrapRecordedByUserId { get; init; }

    /// <summary>The instant the scrap was recorded, or <see langword="null"/> when nothing was scrapped.</summary>
    public DateTimeOffset? ScrapRecordedAtUtc { get; init; }

    /// <summary>The stage the line is at, if any.</summary>
    public Guid? CurrentStageId { get; init; }

    /// <summary>The instant before which the line must not leave a waiting stage, or <see langword="null"/>.</summary>
    public DateTimeOffset? WaitUntilUtc { get; init; }

    /// <summary>The line disposition label, such as <c>InProgress</c>, <c>Split</c>, or <c>Completed</c>.</summary>
    public string? Disposition { get; init; }

    /// <summary>The line's row version as a quoted strong ETag, the token a stage change must send.</summary>
    public required string ETagToken { get; init; }
}

/// <summary>One StageHistory entry of a line or sublot (requirements 4.1, 4.12).</summary>
public sealed record StageHistoryEntryView
{
    /// <summary>The history entry identifier.</summary>
    public required Guid HistoryId { get; init; }

    /// <summary>Whether the entry is a <c>Transition</c> or an Owner <c>Correction</c>.</summary>
    public required string EntryType { get; init; }

    /// <summary>The stage the line left, or <see langword="null"/> when none was recorded.</summary>
    public Guid? PriorStageId { get; init; }

    /// <summary>The stage the line entered.</summary>
    public required Guid StageId { get; init; }

    /// <summary>The user who submitted the entry.</summary>
    public required Guid ActorUserId { get; init; }

    /// <summary>The instant the line entered the stage.</summary>
    public required DateTimeOffset EnteredAtUtc { get; init; }

    /// <summary>The optional note the actor supplied.</summary>
    public string? Note { get; init; }

    /// <summary>The wait override reason or correction reason, or <see langword="null"/>.</summary>
    public string? Reason { get; init; }

    /// <summary>The disposition note recorded with the entry, or <see langword="null"/>.</summary>
    public string? Disposition { get; init; }
}

/// <summary>One stage of a batch's own workflow copy.</summary>
public sealed record BatchStageView
{
    /// <summary>The stage identifier.</summary>
    public required Guid StageId { get; init; }

    /// <summary>The stage name when the batch was created.</summary>
    public required string Name { get; init; }

    /// <summary>The stage position in the workflow; skipped stages leave gaps.</summary>
    public required int SequenceOrder { get; init; }

    /// <summary>The expected wait in whole hours, or <see langword="null"/> when the stage has no wait.</summary>
    public int? ExpectedWaitHours { get; init; }
}
