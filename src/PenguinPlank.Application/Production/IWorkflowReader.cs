using PenguinPlank.Application.Common;

namespace PenguinPlank.Application.Production;

/// <summary>Reads workflow templates as Application read models; no persistence type crosses this boundary.</summary>
public interface IWorkflowReader
{
    /// <summary>Lists templates ordered by name, then identifier.</summary>
    /// <param name="query">The filter and paging intent.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The requested page and the total matching count.</returns>
    Task<Page<WorkflowView>> ListAsync(WorkflowQuery query, CancellationToken cancellationToken);

    /// <summary>Gets one template.</summary>
    /// <param name="workflowId">The template identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The template, or <see langword="null"/> when none matches.</returns>
    Task<WorkflowView?> GetAsync(Guid workflowId, CancellationToken cancellationToken);
}
