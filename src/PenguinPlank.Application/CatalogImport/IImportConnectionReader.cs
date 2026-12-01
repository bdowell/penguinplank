namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Reads the platform and account of an integration connection. It is separate from the connection store
/// and has no mutation, so the import cannot change a connection (requirement 11.5).
/// </summary>
public interface IImportConnectionReader
{
    /// <summary>Reads a connection.</summary>
    /// <param name="connectionId">The connection identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The connection, or <see langword="null"/> when it is unknown.</returns>
    Task<ImportConnection?> GetAsync(Guid connectionId, CancellationToken cancellationToken);
}
