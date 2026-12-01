using PenguinPlank.Contracts.CatalogImport;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>The numbers the confirmation dialog states before an apply (requirement 17.9).</summary>
/// <param name="ProductsToCreate">The number of products the apply would create.</param>
/// <param name="VariantsToCreate">The number of variants the apply would create.</param>
/// <param name="ProductsToUpdate">The number of products the apply would update.</param>
/// <param name="VariantsToUpdate">The number of variants the apply would update.</param>
/// <param name="MappingsToCreate">The number of entity mappings the apply would create.</param>
public sealed record ImportConfirmationCounts(
    int ProductsToCreate,
    int VariantsToCreate,
    int ProductsToUpdate,
    int VariantsToUpdate,
    int MappingsToCreate)
{
    /// <summary>Reads the counts the server computed for the preview's current decisions.</summary>
    /// <param name="preview">The preview.</param>
    /// <returns>The counts to state in the confirmation.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="preview"/> is <see langword="null"/>.</exception>
    public static ImportConfirmationCounts From(ImportPreviewResponse preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return new ImportConfirmationCounts(
            preview.ProductsToCreateCount,
            preview.VariantsToCreateCount,
            preview.ProductsToUpdateCount,
            preview.VariantsToUpdateCount,
            preview.MappingsToCreateCount);
    }
}
