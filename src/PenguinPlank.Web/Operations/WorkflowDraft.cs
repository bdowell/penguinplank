using System.Globalization;
using PenguinPlank.Contracts.Production;

namespace PenguinPlank.Web.Operations;

/// <summary>One editable stage row in the workflow editor.</summary>
public sealed class WorkflowStageRow
{
    /// <summary>Gets or sets the existing stage this row keeps, or <see langword="null"/> for a new stage.</summary>
    public Guid? StageId { get; set; }

    /// <summary>Gets or sets the stage name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the wait text in whole hours; blank means no wait.</summary>
    public string? WaitHours { get; set; }

    /// <summary>Gets or sets a value indicating whether a batch may leave this stage out.</summary>
    public bool IsOptional { get; set; }

    /// <summary>Gets a stable key for rendering, so editing one row does not disturb the others.</summary>
    public Guid RowKey { get; } = Guid.NewGuid();
}

/// <summary>
/// The editable values of a workflow and its ordered stages. The order of <see cref="Stages"/> is the stage order.
/// The server remains the authority on validity; this catches the common mistakes before a round trip.
/// </summary>
public sealed class WorkflowDraft
{
    /// <summary>The longest workflow or stage name the form accepts.</summary>
    public const int MaximumNameLength = 200;

    /// <summary>The longest description the form accepts.</summary>
    public const int MaximumDescriptionLength = 2000;

    /// <summary>The most stages a workflow can have.</summary>
    public const int MaximumStageCount = 50;

    /// <summary>The longest wait a stage can have, in hours (one year).</summary>
    public const int MaximumWaitHours = 24 * 365;

    /// <summary>Gets or sets the workflow name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the description.</summary>
    public string? Description { get; set; }

    /// <summary>Gets or sets a value indicating whether new batches can start from the workflow.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Gets the stage rows in order.</summary>
    public List<WorkflowStageRow> Stages { get; } = [];

    /// <summary>Creates a draft holding the values of a loaded workflow.</summary>
    /// <param name="workflow">The loaded workflow.</param>
    /// <returns>The draft.</returns>
    public static WorkflowDraft From(WorkflowResponse workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        var draft = new WorkflowDraft
        {
            Name = workflow.Name,
            Description = workflow.Description,
            IsActive = workflow.ActiveFlag,
        };
        draft.Stages.AddRange(workflow.Stages.OrderBy(stage => stage.SequenceOrder).Select(stage => new WorkflowStageRow
        {
            StageId = stage.StageId,
            Name = stage.Name,
            WaitHours = stage.ExpectedWaitHours?.ToString(CultureInfo.InvariantCulture),
            IsOptional = stage.IsOptional,
        }));
        return draft;
    }

    /// <summary>Creates an empty draft for a new workflow, with one required stage to start from.</summary>
    /// <returns>The draft.</returns>
    public static WorkflowDraft CreateNew()
    {
        var draft = new WorkflowDraft();
        draft.AddStage();
        return draft;
    }

    /// <summary>Adds a new required stage at the end.</summary>
    /// <returns>The new row.</returns>
    public WorkflowStageRow AddStage()
    {
        var row = new WorkflowStageRow();
        Stages.Add(row);
        return row;
    }

    /// <summary>Removes a stage row. Batches already started keep their own copy of the stage.</summary>
    /// <param name="row">The row to remove.</param>
    public void RemoveStage(WorkflowStageRow row) => Stages.Remove(row);

    /// <summary>Moves a stage one place earlier or later. Moving past either end does nothing.</summary>
    /// <param name="row">The row to move.</param>
    /// <param name="offset">-1 to move up, 1 to move down.</param>
    public void MoveStage(WorkflowStageRow row, int offset)
    {
        int index = Stages.IndexOf(row);
        int target = index + offset;
        if (index < 0 || target < 0 || target >= Stages.Count)
        {
            return;
        }

        Stages.RemoveAt(index);
        Stages.Insert(target, row);
    }

    /// <summary>Checks the draft and builds a create request.</summary>
    /// <param name="contract">The request when there are no problems.</param>
    /// <returns>The problems to show; empty when valid.</returns>
    public IReadOnlyList<string> ValidateForCreate(out CreateWorkflowContract? contract)
    {
        contract = null;
        List<string> problems = Validate(out List<WorkflowStageContract> stages);
        if (problems.Count == 0)
        {
            contract = new CreateWorkflowContract
            {
                Name = Name.Trim(),
                Description = NormalizedDescription,
                Stages = stages,
            };
        }

        return problems;
    }

    /// <summary>Checks the draft and builds an edit request.</summary>
    /// <param name="contract">The request when there are no problems.</param>
    /// <returns>The problems to show; empty when valid.</returns>
    public IReadOnlyList<string> ValidateForUpdate(out UpdateWorkflowContract? contract)
    {
        contract = null;
        List<string> problems = Validate(out List<WorkflowStageContract> stages);
        if (problems.Count == 0)
        {
            contract = new UpdateWorkflowContract
            {
                Name = Name.Trim(),
                Description = NormalizedDescription,
                ActiveFlag = IsActive,
                Stages = stages,
            };
        }

        return problems;
    }

    private string? NormalizedDescription => string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();

    private List<string> Validate(out List<WorkflowStageContract> stages)
    {
        var problems = new List<string>();
        stages = [];
        if (string.IsNullOrWhiteSpace(Name))
        {
            problems.Add("The workflow needs a name.");
        }
        else if (Name.Trim().Length > MaximumNameLength)
        {
            problems.Add($"The workflow name cannot be longer than {MaximumNameLength} characters.");
        }

        if (NormalizedDescription is { Length: > MaximumDescriptionLength })
        {
            problems.Add($"The description cannot be longer than {MaximumDescriptionLength} characters.");
        }

        if (Stages.Count == 0)
        {
            problems.Add("Add at least one stage.");
        }
        else if (Stages.Count > MaximumStageCount)
        {
            problems.Add($"A workflow cannot have more than {MaximumStageCount} stages.");
        }
        else if (Stages.All(row => row.IsOptional))
        {
            problems.Add("Make at least one stage required, so every batch has somewhere to start.");
        }

        for (int index = 0; index < Stages.Count; index++)
        {
            WorkflowStageRow row = Stages[index];
            int number = index + 1;
            if (string.IsNullOrWhiteSpace(row.Name))
            {
                problems.Add($"Stage {number} needs a name.");
            }
            else if (row.Name.Trim().Length > MaximumNameLength)
            {
                problems.Add($"The name of stage {number} cannot be longer than {MaximumNameLength} characters.");
            }

            int? wait = null;
            if (!string.IsNullOrWhiteSpace(row.WaitHours))
            {
                if (int.TryParse(row.WaitHours.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int hours) && hours <= MaximumWaitHours)
                {
                    wait = hours > 0 ? hours : null;
                }
                else
                {
                    problems.Add($"The wait for stage {number} must be a whole number of hours from 0 to {MaximumWaitHours}.");
                }
            }

            stages.Add(new WorkflowStageContract
            {
                StageId = row.StageId,
                Name = row.Name.Trim(),
                ExpectedWaitHours = wait,
                IsOptional = row.IsOptional,
            });
        }

        return problems;
    }
}
