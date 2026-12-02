using PenguinPlank.Application.Production;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps workflow Contracts DTOs to and from the Application requests and read models through explicit
/// field allowlists. The mapper is pure and performs no I/O (coding-standards §1).
/// </summary>
public static class ProductionWorkflowContractMapper
{
    /// <summary>Maps a create body to the Application request.</summary>
    /// <param name="contract">The request body.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static CreateWorkflowRequest ToRequest(CreateWorkflowContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new CreateWorkflowRequest
        {
            Name = contract.Name,
            Description = contract.Description,
            Stages = ToDrafts(contract.Stages),
        };
    }

    /// <summary>Maps an edit body, the route identifier, and the <c>If-Match</c> token to the Application request.</summary>
    /// <param name="contract">The request body.</param>
    /// <param name="workflowId">The template named by the route.</param>
    /// <param name="expectedVersion">The unquoted <c>If-Match</c> token.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static UpdateWorkflowRequest ToRequest(UpdateWorkflowContract contract, Guid workflowId, string expectedVersion)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new UpdateWorkflowRequest
        {
            WorkflowId = workflowId,
            ExpectedVersion = expectedVersion,
            Name = contract.Name,
            Description = contract.Description,
            ActiveFlag = contract.ActiveFlag,
            Stages = ToDrafts(contract.Stages),
        };
    }

    /// <summary>Maps a template read model to its response.</summary>
    /// <param name="view">The read model.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static WorkflowResponse ToResponse(WorkflowView view)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        return new WorkflowResponse
        {
            WorkflowId = view.WorkflowId,
            Name = view.Name,
            Description = view.Description,
            ActiveFlag = view.ActiveFlag,
            ETag = view.ETagToken,
            Stages =
            [
                .. view.Stages.Select(stage => new WorkflowStageResponse
                {
                    StageId = stage.StageId,
                    Name = stage.Name,
                    SequenceOrder = stage.SequenceOrder,
                    ExpectedWaitHours = stage.ExpectedWaitHours,
                    IsOptional = stage.IsOptional,
                }),
            ],
        };
    }

    private static IReadOnlyList<WorkflowStageDraft?>? ToDrafts(IReadOnlyList<WorkflowStageContract?>? stages) =>
        stages is null
            ? null
            : [.. stages.Select(stage => stage is null
                ? null
                : new WorkflowStageDraft(stage.StageId, stage.Name, stage.ExpectedWaitHours, stage.IsOptional ?? false))];
}
