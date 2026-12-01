using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Reads the narrow catalog facts the import planner compares a file against: products, variants, the
/// mappings of one platform and account, and the external references of the platform.
/// </summary>
public interface IImportCatalogFactsReader
{
    /// <summary>Loads the current facts.</summary>
    /// <param name="platform">The connection platform.</param>
    /// <param name="account">The connection account; only its mappings are loaded.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts.</returns>
    Task<ImportCatalogFacts> LoadAsync(string platform, string account, CancellationToken cancellationToken);
}
