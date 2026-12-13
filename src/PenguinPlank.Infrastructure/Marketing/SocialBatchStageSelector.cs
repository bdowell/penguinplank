using PenguinPlank.Domain.Production;

namespace PenguinPlank.Infrastructure.Marketing;

/// <summary>One line of a batch as the stage rule needs it.</summary>
/// <param name="PlannedQuantity">The units on the line.</param>
/// <param name="CurrentStageId">The stage the line is at, or <see langword="null"/> when it has not started.</param>
/// <param name="Disposition">The line disposition text.</param>
internal sealed record StageLine(int PlannedQuantity, Guid? CurrentStageId, string? Disposition);

/// <summary>One stage of the workflow a batch follows.</summary>
/// <param name="StageId">The stage id.</param>
/// <param name="Name">The stage name.</param>
/// <param name="SequenceOrder">The position in the workflow.</param>
internal sealed record StageEntry(Guid StageId, string Name, int SequenceOrder);

/// <summary>
/// Chooses the stage label for a workshop batch: the stage name of the open line with the most units, ties
/// broken by workflow stage order. Pure, so the rule is testable with ordinary values.
/// </summary>
internal static class SocialBatchStageSelector
{
    /// <summary>
    /// Picks the label. A line is open unless it was split, completed or canceled (as the workshop board decides).
    /// </summary>
    /// <param name="lines">The batch's lines.</param>
    /// <param name="stages">The stages of the batch's workflow.</param>
    /// <returns>The stage name, or <see langword="null"/> when no open line is at a known stage.</returns>
    public static string? Select(IReadOnlyList<StageLine> lines, IReadOnlyList<StageEntry> stages)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(stages);

        Dictionary<Guid, StageEntry> byId = [];
        foreach (StageEntry stage in stages)
        {
            byId.TryAdd(stage.StageId, stage);
        }

        StageLine? winner = lines
            .Where(IsOpen)
            .OrderByDescending(line => line.PlannedQuantity)
            .ThenBy(line => OrderOf(line, byId))
            .FirstOrDefault();

        if (winner?.CurrentStageId is not { } stageId || !byId.TryGetValue(stageId, out StageEntry? current))
        {
            return null;
        }

        string label = current.Name.Trim();
        return label.Length == 0 ? null : label;
    }

    private static bool IsOpen(StageLine line) =>
        line.Disposition is not (LineDispositions.Split or LineDispositions.Completed or LineDispositions.Canceled);

    // A line that has not started, or sits at an unknown stage, sorts before every real stage.
    private static int OrderOf(StageLine line, Dictionary<Guid, StageEntry> byId) =>
        line.CurrentStageId is { } id && byId.TryGetValue(id, out StageEntry? stage) ? stage.SequenceOrder : int.MinValue;
}
