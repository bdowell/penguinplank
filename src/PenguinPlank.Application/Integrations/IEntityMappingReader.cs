using PenguinPlank.Application.Common;

namespace PenguinPlank.Application.Integrations;

/// <summary>Read boundary that lists external-to-internal mappings for the Owner (requirement R11 / 3.4).</summary>
public interface IEntityMappingReader
{
    /// <summary>
    /// Lists mappings ordered by platform, account, and external id (a unique, stable order).
    /// </summary>
    /// <param name="query">The filter and paging intent.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The requested page of mappings with the total matching count.</returns>
    Task<Page<EntityMappingRecord>> ListAsync(EntityMappingQuery query, CancellationToken cancellationToken);
}
