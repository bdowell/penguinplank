using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PenguinPlank.Api.Workers;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Application.Common;
using PenguinPlank.Infrastructure.Catalog.Import;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Api.Composition;

/// <summary>
/// Registers the catalog CSV import module: validated options, use cases, and the
/// Infrastructure stores they compose (requirements 1.8, 13.1).
/// </summary>
/// <remarks>
/// <para>
/// Every store, the transaction runner, and every use case is <b>scoped</b>: they capture the
/// scoped <c>PenguinPlankDbContext</c> directly or through a scoped dependency, so a singleton
/// would capture a scoped context (coding-standards §2). The only singletons are the validated
/// <see cref="CatalogImportOptions"/> instance and the stateless uniqueness-violation classifier.
/// </para>
/// <para>
/// This extension assumes <c>AddPenguinPlankCatalog</c> (identifier generator, clock),
/// <c>AddPenguinPlankIdempotency</c>, <c>AddPenguinPlankAuditing</c>, the catalog persistence
/// registration and the entity-mapping registration have run. It does not map endpoints. It
/// registers the retention hosted service only when a database connection string is configured.
/// </para>
/// </remarks>
public static class CatalogImportServiceCollectionExtensions
{
    /// <summary>
    /// Registers the import options (validated at startup), stores, transaction runner, and use cases.
    /// </summary>
    /// <param name="services">The service collection to populate.</param>
    /// <param name="configuration">Configuration holding the optional <c>CatalogImport</c> section.</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">
    /// Thrown when <paramref name="services"/> or <paramref name="configuration"/> is <see langword="null"/>.
    /// </exception>
    public static IServiceCollection AddCatalogImport(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        System.ArgumentNullException.ThrowIfNull(services);
        System.ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<CatalogImportOptions>()
            .Bind(configuration.GetSection(CatalogImportOptions.SectionName))
            .Validate(options => options.IsValid(), "CatalogImport options require positive values.")
            .ValidateOnStart();

        // Use cases take the options type directly; expose the validated value as a plain instance.
        services.TryAddSingleton(provider => provider.GetRequiredService<IOptions<CatalogImportOptions>>().Value);

        // Stateless: classifies SQL Server duplicate-key errors and holds no context.
        services.TryAddSingleton<IUniquenessViolationClassifier, SqlServerUniquenessViolationClassifier>();

        // Infrastructure stores (scoped: they capture the scoped DbContext).
        services.AddScoped<IImportPreviewStore, EfImportPreviewStore>();
        services.AddScoped<IImportCatalogFactsReader, EfImportCatalogFactsReader>();
        services.AddScoped<IExternalReferenceStore, EfExternalReferenceStore>();
        services.AddScoped<IImportRunStore, EfImportRunStore>();
        services.AddScoped<IImportConnectionReader, EfImportConnectionReader>();
        services.AddScoped<ITransactionRunner, EfTransactionRunner>();
        services.AddScoped<IImportFailureAuditor, EfImportFailureAuditor>();

        // Use cases (scoped: they depend on the scoped stores).
        services.AddScoped<CreateImportPreviewUseCase>();
        services.AddScoped<UpdateImportDecisionsUseCase>();
        services.AddScoped<GetImportPreviewUseCase>();
        services.AddScoped<ListImportPreviewRowsUseCase>();
        services.AddScoped<BuildImportReportUseCase>();
        services.AddScoped<ApplyImportPreviewUseCase>();
        services.AddScoped<GetImportRunUseCase>();
        services.AddScoped<PurgeExpiredImportPreviewsUseCase>();

        // Without a database there is nothing to purge; skip the loop so a build-only host starts.
        if (!string.IsNullOrWhiteSpace(
                configuration.GetConnectionString(ServiceCollectionExtensions.DatabaseConnectionName)))
        {
            services.AddHostedService<ImportPreviewRetentionHostedService>();
        }

        return services;
    }
}
