using PenguinPlank.Contracts.Production;

namespace PenguinPlank.Web.Operations;

/// <summary>Applies a server response to an in-memory workshop board without any I/O.</summary>
public static class BoardViewPatcher
{
    /// <summary>
    /// Returns a board in which one line reflects the stage change the server confirmed. The line is updated in its
    /// batch and moved to the matching stage column of its workflow, so both views of the board stay consistent.
    /// </summary>
    /// <param name="view">The current board. It is not modified.</param>
    /// <param name="progress">The server's response to the stage change.</param>
    /// <returns>
    /// The patched board, or <paramref name="view"/> itself when the line is not on the board or the new stage is not
    /// one of the batch's stages.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static WorkshopBoardView ApplyProgress(WorkshopBoardView view, LineProgressResponse progress)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(progress);

        BoardBatch? owner = view.Batches.FirstOrDefault(
            batch => batch.OpenLines.Any(line => line.LineId == progress.LineId));
        if (owner is null)
        {
            return view;
        }

        List<StageOption> stages = [.. owner.Stages];
        int index = stages.FindIndex(stage => stage.StageId == progress.CurrentStageId);
        if (index < 0)
        {
            return view;
        }

        StageOption? next = index + 1 < stages.Count ? stages[index + 1] : null;
        BoardLine? patched = null;
        List<BoardBatch> batches = [];
        foreach (BoardBatch batch in view.Batches)
        {
            if (batch.BatchId != owner.BatchId)
            {
                batches.Add(batch);
                continue;
            }

            IReadOnlyList<BoardLine> lines =
            [
                .. batch.OpenLines.Select(line =>
                {
                    if (line.LineId != progress.LineId)
                    {
                        return line;
                    }

                    patched = line with
                    {
                        StageId = progress.CurrentStageId,
                        StageName = stages[index].Name,
                        NextStageId = next?.StageId,
                        NextStageName = next?.Name,
                        WaitUntilUtc = progress.WaitUntilUtc,
                        ETag = progress.ETag,
                    };
                    return patched;
                }),
            ];
            batches.Add(batch with { OpenLines = lines });
        }

        return new WorkshopBoardView(PatchWorkflows(view.Workflows, owner.WorkflowId, patched!), batches);
    }

    private static List<BoardWorkflow> PatchWorkflows(
        IReadOnlyList<BoardWorkflow> workflows,
        Guid workflowId,
        BoardLine patched)
    {
        List<BoardWorkflow> result = [];
        foreach (BoardWorkflow workflow in workflows)
        {
            result.Add(workflow.WorkflowId == workflowId ? MoveLine(workflow, patched) : workflow);
        }

        return result;
    }

    private static BoardWorkflow MoveLine(BoardWorkflow workflow, BoardLine patched)
    {
        bool hasTarget = workflow.Stages.Any(stage => stage.StageId == patched.StageId);
        List<BoardStage> stages = [];
        foreach (BoardStage stage in workflow.Stages)
        {
            List<BoardLine> lines = [.. stage.Lines.Where(line => line.LineId != patched.LineId)];
            if (stage.StageId == patched.StageId)
            {
                lines.Add(patched);
            }
            else if (lines.Count == 0 && stage.Lines.Count > 0 && IsDerivedColumn(stage))
            {
                // The builder only creates the not-started and removed-stage columns while they hold lines.
                continue;
            }

            stages.Add(stage with { Lines = lines });
        }

        if (!hasTarget)
        {
            stages.Add(new BoardStage(patched.StageId, patched.StageName, [patched]));
        }

        return workflow with { Stages = stages };
    }

    private static bool IsDerivedColumn(BoardStage stage)
    {
        return stage.StageId is null || stage.StageId == Guid.Empty;
    }
}
