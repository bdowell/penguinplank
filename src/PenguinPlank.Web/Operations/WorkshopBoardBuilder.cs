using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Contracts.Production;

namespace PenguinPlank.Web.Operations;

/// <summary>Builds the workshop board from API responses without any I/O.</summary>
public static class WorkshopBoardBuilder
{
    /// <summary>The batch status of a completed batch; such batches are not on the board.</summary>
    public const string CompletedBatchStatus = "Completed";

    /// <summary>The status of a canceled batch, and the disposition of its lines.</summary>
    public const string CanceledStatus = "Canceled";

    /// <summary>The line disposition of a line replaced by sublots.</summary>
    public const string SplitDisposition = "Split";

    /// <summary>The line disposition of a completed line.</summary>
    public const string CompletedDisposition = "Completed";

    /// <summary>The name of the column that holds lines that have not entered a stage.</summary>
    public const string NotStartedName = "Not started";

    /// <summary>The name of the column that holds lines at a stage no longer in the workflow.</summary>
    public const string RemovedStageName = "Stage no longer in workflow";

    private const int ShortIdLength = 8;

    /// <summary>Builds the board.</summary>
    /// <param name="workflows">The workflows with their stages.</param>
    /// <param name="batches">The batches with their lines.</param>
    /// <param name="deadlines">The dashboard's production deadlines, which carry the server's overdue and event-proximity flags.</param>
    /// <param name="variantLabels">The variant display labels by variant id.</param>
    /// <returns>The board.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static WorkshopBoardView Build(
        IReadOnlyList<WorkflowResponse> workflows,
        IReadOnlyList<ProductionBatchDetailResponse> batches,
        IReadOnlyList<DashboardBatchResponse> deadlines,
        IReadOnlyDictionary<Guid, string> variantLabels)
    {
        ArgumentNullException.ThrowIfNull(workflows);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(deadlines);
        ArgumentNullException.ThrowIfNull(variantLabels);

        Dictionary<Guid, DashboardBatchResponse> flagsByBatch = deadlines
            .GroupBy(item => item.BatchId)
            .ToDictionary(group => group.Key, group => group.First());
        Dictionary<Guid, WorkflowResponse> workflowById = workflows.ToDictionary(workflow => workflow.WorkflowId);

        List<ProductionBatchDetailResponse> openBatches = [.. batches
            .Where(IsOpenBatch)
            .OrderBy(batch => batch.TargetDate is null)
            .ThenBy(batch => batch.TargetDate)
            .ThenByDescending(batch => batch.Priority)
            .ThenBy(batch => batch.CreatedAtUtc)];

        var boardBatches = new List<BoardBatch>();
        var linesByWorkflow = new Dictionary<Guid, List<BoardLine>>();
        foreach (ProductionBatchDetailResponse batch in openBatches)
        {
            workflowById.TryGetValue(batch.WorkflowId, out WorkflowResponse? workflow);
            flagsByBatch.TryGetValue(batch.BatchId, out DashboardBatchResponse? flags);
            IReadOnlyList<StageOption> batchStages = StagesFor(batch, workflow);
            List<BoardLine> lines = [.. batch.Lines
                .Where(IsOpenLine)
                .Select(line => ToBoardLine(batch, line, batchStages, flags, variantLabels))];

            boardBatches.Add(new BoardBatch(
                batch.BatchId,
                batch.WorkflowId,
                workflow?.Name ?? "Unknown workflow",
                batch.Status,
                batch.Priority,
                batch.TargetDate,
                batch.PlannedQuantity,
                batch.CompletedQuantity,
                flags?.IsOverdue ?? false,
                flags?.IsDueBeforeNextEvent ?? false,
                lines,
                batchStages,
                batch.ETag,
                batch.CanDelete,
                batch.SourceOrder is { } order ? order.Channel + " order " + order.OrderNumber : null,
                batch.SourceOrder?.OrderId,
                batch.SourceOrder?.Channel,
                batch.Event is { } linked ? new BatchEventLink(linked.EventId, linked.Name, linked.Date) : null,
                batch.TargetDateFromEvent));

            if (!linesByWorkflow.TryGetValue(batch.WorkflowId, out List<BoardLine>? workflowLines))
            {
                workflowLines = [];
                linesByWorkflow[batch.WorkflowId] = workflowLines;
            }

            workflowLines.AddRange(lines);
        }

        List<BoardWorkflow> boardWorkflows = [];
        foreach ((Guid workflowId, List<BoardLine> lines) in linesByWorkflow)
        {
            workflowById.TryGetValue(workflowId, out WorkflowResponse? workflow);
            boardWorkflows.Add(BuildWorkflow(workflowId, workflow, lines));
        }

        return new WorkshopBoardView(
            [.. boardWorkflows.OrderBy(workflow => workflow.Name, StringComparer.OrdinalIgnoreCase)],
            boardBatches);
    }

    /// <summary>Determines whether a line is still in production.</summary>
    /// <param name="line">The line.</param>
    /// <returns><see langword="true"/> when the line was neither split nor completed.</returns>
    public static bool IsOpenLine(ProductionBatchLineResponse line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return !string.Equals(line.Disposition, SplitDisposition, StringComparison.Ordinal)
            && !string.Equals(line.Disposition, CompletedDisposition, StringComparison.Ordinal)
            && !string.Equals(line.Disposition, CanceledStatus, StringComparison.Ordinal);
    }

    /// <summary>Returns whether a batch belongs on the board: it is neither completed nor canceled.</summary>
    /// <param name="batch">The batch.</param>
    /// <returns><see langword="true"/> for a batch that is still in production.</returns>
    public static bool IsOpenBatch(ProductionBatchResponse batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return !string.Equals(batch.Status, CompletedBatchStatus, StringComparison.Ordinal)
            && !string.Equals(batch.Status, CanceledStatus, StringComparison.Ordinal);
    }

    /// <summary>Gets the label shown for a variant.</summary>
    /// <param name="variantId">The variant id.</param>
    /// <param name="variantLabels">The known labels.</param>
    /// <returns>The label, or a short id when the variant is unknown.</returns>
    public static string VariantLabel(Guid variantId, IReadOnlyDictionary<Guid, string> variantLabels)
    {
        ArgumentNullException.ThrowIfNull(variantLabels);
        return variantLabels.TryGetValue(variantId, out string? label)
            ? label
            : $"Variant {variantId.ToString("N")[..ShortIdLength]}";
    }

    /// <summary>
    /// Returns the stages a batch follows, in order. A batch carries its own workflow copy, which leaves out any
    /// optional stages skipped for that job and ignores later workflow edits; a batch without one falls back to the
    /// current workflow template.
    /// </summary>
    /// <param name="batch">The batch.</param>
    /// <param name="workflow">The batch's workflow template, or <see langword="null"/> when it is unknown.</param>
    /// <returns>The stages in order.</returns>
    public static IReadOnlyList<StageOption> StagesFor(ProductionBatchDetailResponse batch, WorkflowResponse? workflow)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Stages.Count > 0)
        {
            return [.. batch.Stages.OrderBy(stage => stage.SequenceOrder).Select(stage => new StageOption(stage.StageId, stage.Name))];
        }

        return workflow is null
            ? []
            : [.. workflow.Stages.OrderBy(stage => stage.SequenceOrder).Select(stage => new StageOption(stage.StageId, stage.Name))];
    }

    private static BoardLine ToBoardLine(
        ProductionBatchDetailResponse batch,
        ProductionBatchLineResponse line,
        IReadOnlyList<StageOption> batchStages,
        DashboardBatchResponse? flags,
        IReadOnlyDictionary<Guid, string> variantLabels)
    {
        List<StageOption> stages = [.. batchStages];
        int index = line.CurrentStageId is Guid current ? stages.FindIndex(stage => stage.StageId == current) : -1;

        string stageName;
        if (line.CurrentStageId is null)
        {
            stageName = NotStartedName;
        }
        else
        {
            stageName = index >= 0 ? stages[index].Name : RemovedStageName;
        }

        StageOption? next = line.CurrentStageId is null
            ? stages.FirstOrDefault()
            : index >= 0 && index + 1 < stages.Count ? stages[index + 1] : null;

        return new BoardLine(
            batch.BatchId,
            line.LineId,
            VariantLabel(line.VariantId, variantLabels),
            line.PlannedQuantity,
            line.CurrentStageId,
            stageName,
            next?.StageId,
            next?.Name,
            line.WaitUntilUtc,
            line.ETag,
            batch.Priority,
            batch.TargetDate,
            flags?.IsOverdue ?? false,
            flags?.IsDueBeforeNextEvent ?? false,
            line.ReworkQuantity > 0,
            line.VariantId);
    }

    private static BoardWorkflow BuildWorkflow(Guid workflowId, WorkflowResponse? workflow, List<BoardLine> lines)
    {
        var stages = new List<BoardStage>();
        HashSet<Guid> known = [];
        if (lines.Any(line => line.StageId is null))
        {
            stages.Add(new BoardStage(null, NotStartedName, [.. lines.Where(line => line.StageId is null)]));
        }

        foreach (WorkflowStageResponse stage in (workflow?.Stages ?? []).OrderBy(stage => stage.SequenceOrder))
        {
            known.Add(stage.StageId);
            stages.Add(new BoardStage(stage.StageId, stage.Name, [.. lines.Where(line => line.StageId == stage.StageId)]));
        }

        List<BoardLine> orphaned = [.. lines.Where(line => line.StageId is Guid id && !known.Contains(id))];
        if (orphaned.Count > 0)
        {
            stages.Add(new BoardStage(Guid.Empty, RemovedStageName, orphaned));
        }

        return new BoardWorkflow(workflowId, workflow?.Name ?? "Unknown workflow", stages);
    }
}
