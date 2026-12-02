using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>A line or sublot that must be dispositioned at completion.</summary>
/// <param name="LineId">The line identifier.</param>
/// <param name="Quantity">The quantity of the line.</param>
public sealed record CompletableLine(Guid LineId, int Quantity);

/// <summary>The quality disposition an actor chose for one line or sublot.</summary>
/// <param name="LineId">The line the disposition applies to.</param>
/// <param name="Accepted">The accepted quantity.</param>
/// <param name="Rework">The quantity sent back for rework.</param>
/// <param name="Scrap">The scrapped quantity.</param>
/// <param name="ReworkStageId">The snapshot stage the rework quantity returns to. Required when rework is positive.</param>
/// <param name="ScrapReason">The reason for the scrap. Required when scrap is positive.</param>
public sealed record LineDisposition(
    Guid LineId,
    int Accepted,
    int Rework,
    int Scrap,
    Guid? ReworkStageId,
    string? ScrapReason);

/// <summary>
/// Decides whether a set of quality dispositions is a complete and acceptable completion of a batch
/// (requirements 5.1, 5.2, 5.7, 5.8).
/// </summary>
/// <remarks>
/// Pure and free of I/O. Lines that were split into sublots are containers and are not passed in: the sublots
/// carry the quantity, so it is dispositioned once.
/// </remarks>
public static class BatchCompletionPolicy
{
    /// <summary>The status of a batch whose completion has been recorded.</summary>
    public const string CompletedBatchStatus = "Completed";

    /// <summary>The disposition text recorded on the stage history entry of a rework return.</summary>
    public const string ReworkHistoryDisposition = "Rework";

    /// <summary>Validates the dispositions against the lines that must be dispositioned.</summary>
    /// <param name="lines">The lines and sublots that carry quantity and are not yet dispositioned.</param>
    /// <param name="dispositions">The dispositions the actor supplied.</param>
    /// <param name="snapshot">The batch's workflow snapshot, which the rework stage must belong to.</param>
    /// <returns>
    /// Success, or a failure: <see cref="ErrorCode.Validation"/> for a malformed disposition, an unknown stage or a
    /// missing reason, and <see cref="ErrorCode.DispositionIncomplete"/> when a line has no disposition or its
    /// quantities do not add up.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static Result Validate(
        IReadOnlyList<CompletableLine> lines,
        IReadOnlyList<LineDisposition> dispositions,
        WorkflowSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(dispositions);
        ArgumentNullException.ThrowIfNull(snapshot);

        Dictionary<Guid, CompletableLine> lineById = lines.ToDictionary(line => line.LineId);
        var seen = new HashSet<Guid>();
        foreach (LineDisposition disposition in dispositions)
        {
            if (!lineById.ContainsKey(disposition.LineId))
            {
                return Result.Failure(
                    ErrorCode.Validation,
                    $"Line {disposition.LineId:D} is not a line that can be completed. A line that was split is completed through its sublots.");
            }

            if (!seen.Add(disposition.LineId))
            {
                return Result.Failure(ErrorCode.Validation, $"Line {disposition.LineId:D} has more than one disposition.");
            }
        }

        foreach (CompletableLine line in lines)
        {
            if (!seen.Contains(line.LineId))
            {
                return Result.Failure(
                    ErrorCode.DispositionIncomplete,
                    $"Line {line.LineId:D} needs a quality disposition for every unit.");
            }
        }

        foreach (LineDisposition disposition in dispositions)
        {
            Result line = ValidateLine(lineById[disposition.LineId], disposition, snapshot);
            if (line.IsFailure)
            {
                return line;
            }
        }

        return Result.Success();
    }

    private static Result ValidateLine(CompletableLine line, LineDisposition disposition, WorkflowSnapshot snapshot)
    {
        Result sums = QualityDispositionPolicy.ValidateDispositionSumsToQuantity(
            line.Quantity,
            disposition.Accepted,
            disposition.Rework,
            disposition.Scrap);
        if (sums.IsFailure)
        {
            return sums;
        }

        if (disposition.Rework > 0)
        {
            if (disposition.ReworkStageId is not Guid stageId || stageId == Guid.Empty)
            {
                return Result.Failure(
                    ErrorCode.Validation,
                    $"Line {line.LineId:D} has rework units, so the stage they return to is required.");
            }

            Result stage = WorkflowSnapshotPolicy.ValidateStageInSnapshot(snapshot, stageId);
            if (stage.IsFailure)
            {
                return stage;
            }
        }

        if (disposition.Scrap > 0 && string.IsNullOrWhiteSpace(disposition.ScrapReason))
        {
            return Result.Failure(ErrorCode.Validation, $"Line {line.LineId:D} has scrapped units, so a reason is required.");
        }

        return disposition.ScrapReason is { Length: > StageHistory.MaximumTextLength }
            ? Result.Failure(
                ErrorCode.Validation,
                $"The scrap reason must be at most {StageHistory.MaximumTextLength} characters.")
            : Result.Success();
    }
}
