using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// The EF Core implementation of <see cref="IExternalReferenceStore"/>. It adds references to the tracked
/// context and never saves; the apply transaction owner calls <c>SaveChanges</c>.
/// </summary>
public sealed class EfExternalReferenceStore : IExternalReferenceStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the store over the scoped application database context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="identifierGenerator">The generator for new reference identifiers.</param>
    /// <param name="timeProvider">The clock that stamps new references.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public EfExternalReferenceStore(
        PenguinPlankDbContext dbContext,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContext = dbContext;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public Task AddProductRefAsync(Guid productId, string platform, string externalId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();

        _dbContext.ProductExternalRefs.Add(new ProductExternalRef
        {
            Id = _identifierGenerator.NewId(),
            ProductId = productId,
            Platform = platform,
            ExternalId = externalId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
        });

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task AddVariantRefAsync(Guid variantId, string platform, string externalId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();

        _dbContext.VariantExternalRefs.Add(new VariantExternalRef
        {
            Id = _identifierGenerator.NewId(),
            VariantId = variantId,
            Platform = platform,
            ExternalId = externalId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
        });

        return Task.CompletedTask;
    }
}
