using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>
/// Validates the shape of a production batch creation request: a workflow, a target date, a priority, and at
/// least one line with a variant and a positive whole quantity (requirements 3.3, 3.6).
/// </summary>
/// <remarks>
/// Pure and free of I/O. Whether the workflow and variants exist, and whether the variants are archived, needs
/// stored data and is decided by the use case.
/// </remarks>
public static class BatchCreationPolicy
{
    /// <summary>The status of a batch that has been created and not yet worked on.</summary>
    public const string InitialBatchStatus = "Planned";

    /// <summary>The disposition of a line that has been created and has not been dispositioned.</summary>
    public const string InitialLineDisposition = "InProgress";

    /// <summary>The largest permitted priority. A higher number runs sooner.</summary>
    public const int MaximumPriority = 1000;

    /// <summary>The largest number of lines one batch may hold.</summary>
    public const int MaximumLineCount = 200;

    /// <summary>The largest planned quantity of one line. It keeps the batch total within an <see cref="int"/>.</summary>
    public const int MaximumLineQuantity = 1_000_000;

    /// <summary>Validates the creation inputs.</summary>
    /// <param name="workflowId">The selected workflow template.</param>
    /// <param name="targetDate">The target completion date.</param>
    /// <param name="plannedStartDate">The planned start date the target is compared with.</param>
    /// <param name="priority">The batch priority.</param>
    /// <param name="lines">The batch lines.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure naming the first problem.</returns>
    public static Result Validate(
        Guid? workflowId,
        DateOnly? targetDate,
        DateOnly plannedStartDate,
        int? priority,
        IReadOnlyList<BatchLineDraft?>? lines)
    {
        if (workflowId is null || workflowId == Guid.Empty)
        {
            return Invalid("A workflow is required.");
        }

        if (targetDate is null)
        {
            return Invalid("A target date is required.");
        }

        if (targetDate.Value < plannedStartDate)
        {
            return Invalid("The target date cannot be earlier than the planned start date.");
        }

        if (priority is null)
        {
            return Invalid("A priority is required.");
        }

        if (priority < 0 || priority > MaximumPriority)
        {
            return Invalid($"The priority must be between 0 and {MaximumPriority}.");
        }

        if (lines is null || lines.Count == 0)
        {
            return Invalid("A batch needs at least one line.");
        }

        if (lines.Count > MaximumLineCount)
        {
            return Invalid($"A batch cannot have more than {MaximumLineCount} lines.");
        }

        for (int index = 0; index < lines.Count; index++)
        {
            Result lineResult = ValidateLine(lines[index], index + 1);
            if (lineResult.IsFailure)
            {
                return lineResult;
            }
        }

        return Result.Success();
    }

    private static Result ValidateLine(BatchLineDraft? line, int lineNumber)
    {
        if (line is null || line.VariantId is null || line.VariantId == Guid.Empty)
        {
            return Invalid($"Line {lineNumber} needs a product variant.");
        }

        if (line.Quantity is null || line.Quantity <= 0 || line.Quantity > MaximumLineQuantity)
        {
            return Invalid($"Line {lineNumber} needs a whole planned quantity from 1 to {MaximumLineQuantity}.");
        }

        return Result.Success();
    }

    private static Result Invalid(string message) => Result.Failure(ErrorCode.Validation, message);
}
