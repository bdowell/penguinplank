using System.Globalization;
using PenguinPlank.Contracts.Production;

namespace PenguinPlank.Web.Operations;

/// <summary>One variant-and-quantity row of a batch being created.</summary>
public sealed class BatchLineDraft
{
    /// <summary>Gets or sets the selected variant id text.</summary>
    public string? VariantId { get; set; }

    /// <summary>Gets or sets the quantity text.</summary>
    public string? Quantity { get; set; }
}

/// <summary>The values an Owner is entering for a new production batch.</summary>
public sealed class BatchCreateDraft
{
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>Gets or sets the selected workflow id text.</summary>
    public string? WorkflowId { get; set; }

    /// <summary>Gets or sets the target date text (<c>yyyy-MM-dd</c>).</summary>
    public string? TargetDate { get; set; }

    /// <summary>Gets or sets the planned start date text (<c>yyyy-MM-dd</c>).</summary>
    public string? PlannedStartDate { get; set; }

    /// <summary>Gets or sets the Event the stock batch is prepared for; without a target date the Event's date is used.</summary>
    public string? EventId { get; set; }

    /// <summary>The priority a batch gets when the field is left blank.</summary>
    public const int DefaultPriority = 0;

    /// <summary>Gets or sets the priority text.</summary>
    public string? Priority { get; set; }

    /// <summary>Gets the rows of the batch.</summary>
    public List<BatchLineDraft> Lines { get; } = [new BatchLineDraft()];

    /// <summary>Gets the optional stages the Owner unticked for this batch.</summary>
    public HashSet<Guid> SkippedStageIds { get; } = [];

    /// <summary>Includes or skips an optional stage. Required stages are always included.</summary>
    /// <param name="stage">The stage.</param>
    /// <param name="included">Whether the batch goes through the stage.</param>
    public void SetStageIncluded(WorkflowStageResponse stage, bool included)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (included || !stage.IsOptional)
        {
            SkippedStageIds.Remove(stage.StageId);
            return;
        }

        SkippedStageIds.Add(stage.StageId);
    }

    /// <summary>Returns whether the batch goes through a stage.</summary>
    /// <param name="stage">The stage.</param>
    /// <returns><see langword="true"/> unless the stage is optional and was unticked.</returns>
    public bool IsStageIncluded(WorkflowStageResponse stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return !stage.IsOptional || !SkippedStageIds.Contains(stage.StageId);
    }

    /// <summary>Checks the draft and builds the contract. The server remains the authority.</summary>
    /// <param name="contract">The contract when there are no problems.</param>
    /// <returns>The problems to show; empty when valid.</returns>
    public IReadOnlyList<string> Validate(out CreateBatchContract? contract) => Validate(null, out contract);

    /// <summary>
    /// Checks the draft against the chosen workflow and builds the contract. Only optional stages of that workflow
    /// are sent as skipped, and at least one stage must stay included. The server remains the authority.
    /// </summary>
    /// <param name="workflow">The chosen workflow, or <see langword="null"/> when its stages are not known.</param>
    /// <param name="contract">The contract when there are no problems.</param>
    /// <returns>The problems to show; empty when valid.</returns>
    public IReadOnlyList<string> Validate(WorkflowResponse? workflow, out CreateBatchContract? contract)
    {
        contract = null;
        var problems = new List<string>();

        if (!Guid.TryParse(WorkflowId, out Guid workflowId))
        {
            problems.Add("Choose a workflow.");
        }

        // The server requires a target date; the priority defaults to 0, the lowest, when left blank.
        DateOnly? target = ReadDate(TargetDate, "target date", problems);
        Guid? eventId = Guid.TryParse(EventId, out Guid linked) ? linked : null;
        if (target is null && string.IsNullOrWhiteSpace(TargetDate) && eventId is null)
        {
            problems.Add("Enter a target date, or choose an event to use its date.");
        }

        DateOnly? plannedStart = ReadDate(PlannedStartDate, "planned start date", problems);
        int? priority = ReadPriority(problems);

        var lines = new List<BatchLineContract?>();
        for (int index = 0; index < Lines.Count; index++)
        {
            BatchLineDraft line = Lines[index];
            int number = index + 1;
            bool hasVariant = Guid.TryParse(line.VariantId, out Guid variantId);
            bool hasQuantity = int.TryParse(line.Quantity?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int quantity) && quantity > 0;
            if (!hasVariant)
            {
                problems.Add($"Line {number}: choose a variant.");
            }

            if (!hasQuantity)
            {
                problems.Add($"Line {number}: the quantity must be a positive whole number.");
            }

            if (hasVariant && hasQuantity)
            {
                lines.Add(new BatchLineContract { VariantId = variantId, Quantity = quantity });
            }
        }

        if (Lines.Count == 0)
        {
            problems.Add("Add at least one line.");
        }

        List<Guid> skipped = workflow is null
            ? []
            : [.. workflow.Stages
                .Where(stage => stage.IsOptional && SkippedStageIds.Contains(stage.StageId))
                .OrderBy(stage => stage.SequenceOrder)
                .Select(stage => stage.StageId)];
        if (workflow is not null && workflow.Stages.Count > 0 && skipped.Count == workflow.Stages.Count)
        {
            problems.Add("Keep at least one stage ticked.");
        }

        if (problems.Count == 0)
        {
            contract = new CreateBatchContract
            {
                WorkflowId = workflowId,
                TargetDate = target,
                PlannedStartDate = plannedStart,
                Priority = priority,
                Lines = lines,
                SkippedStageIds = skipped.Count == 0 ? null : skipped,
                EventId = eventId,
            };
        }

        return problems;
    }

    private static DateOnly? ReadDate(string? text, string name, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (DateOnly.TryParseExact(text.Trim(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
        {
            return date;
        }

        problems.Add($"Enter the {name} as a valid date.");
        return null;
    }

    private int? ReadPriority(List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(Priority))
        {
            return DefaultPriority;
        }

        if (int.TryParse(Priority.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int priority))
        {
            return priority;
        }

        problems.Add("The priority must be a whole number, zero or more.");
        return null;
    }
}
