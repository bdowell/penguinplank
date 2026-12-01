using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// The EF Core implementation of <see cref="IImportCatalogFactsReader"/>. It reads narrow no-tracking
/// projections, one query per table, and returns only domain fact records.
/// </summary>
/// <remarks>
/// A product or variant is reported as archived when its <c>ActiveFlag</c> is false. Mappings are limited to
/// the connection's platform and account and to the owner types Product and ProductVariant; external
/// references are limited to the platform.
/// </remarks>
public sealed class EfImportCatalogFactsReader : IImportCatalogFactsReader
{
    private const string ProductOwnerType = "Product";
    private const string VariantOwnerType = "ProductVariant";

    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped application database context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfImportCatalogFactsReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<ImportCatalogFacts> LoadAsync(string platform, string account, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(account);

        List<ExistingProductFact> products = await _dbContext.Products
            .AsNoTracking()
            .Select(product => new ExistingProductFact(
                product.Id,
                product.Name,
                product.Category,
                product.PublicDescription,
                !product.ActiveFlag))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ExistingVariantFact> variants = await _dbContext.ProductVariants
            .AsNoTracking()
            .Select(variant => new ExistingVariantFact(
                variant.Id,
                variant.ProductId,
                variant.Sku,
                variant.Barcode,
                variant.RetailPrice,
                !variant.ActiveFlag))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ExistingMappingFact> mappings = await _dbContext.EntityMappings
            .AsNoTracking()
            .Where(mapping => mapping.Platform == platform
                && mapping.Account == account
                && (mapping.OwnerType == ProductOwnerType || mapping.OwnerType == VariantOwnerType))
            .Select(mapping => new ExistingMappingFact(mapping.ExternalId, mapping.OwnerType, mapping.InternalId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ExistingExternalRefFact> externalRefs = await _dbContext.ProductExternalRefs
            .AsNoTracking()
            .Where(reference => reference.Platform == platform)
            .Select(reference => new ExistingExternalRefFact(reference.ExternalId, ProductOwnerType, reference.ProductId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ExistingExternalRefFact> variantRefs = await _dbContext.VariantExternalRefs
            .AsNoTracking()
            .Where(reference => reference.Platform == platform)
            .Select(reference => new ExistingExternalRefFact(reference.ExternalId, VariantOwnerType, reference.VariantId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        externalRefs.AddRange(variantRefs);

        return new ImportCatalogFacts(products, variants, mappings, externalRefs);
    }
}
