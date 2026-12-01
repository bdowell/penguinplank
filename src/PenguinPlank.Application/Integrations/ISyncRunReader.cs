using PenguinPlank.Application.Common;

namespace PenguinPlank.Application.Integrations;

/// <summary>Read boundary that lists sync runs for the Owner (requirement R11 / 3.12).</summary>
public interface ISyncRunReader
{
    /// <summary>Lists sync runs, newest first, with a stable tie-break on the run identifier.</summary>
    /// <param name="query">The filter and paging intent.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The requested page of runs with the total matching count.</returns>
    Task<Page<SyncRunView>> ListAsync(SyncRunQuery query, CancellationToken cancellationToken);
}
