using Microsoft.Extensions.DependencyInjection.Extensions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Infrastructure.Inventory;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers the Phase B inventory services.</summary>
/// <remarks>
/// Everything is scoped because the stock command service captures the scoped
/// <c>PenguinPlankDbContext</c> (coding-standards §2). It assumes <c>AddPenguinPlankCatalog</c> has
/// registered the identifier generator and clock, and that the idempotency pipeline is registered.
/// </remarks>
public static class InventoryServiceCollectionExtensions
{
    /// <summary>Registers the stock command service, reader, use case, and the transaction runner they use.</summary>
    /// <param name="services">The service collection to populate.</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddPenguinPlankInventory(this IServiceCollection services)
    {
        System.ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<ITransactionRunner, EfTransactionRunner>();
        services.AddScoped<IStockCommandService, EfStockCommandService>();
        services.AddScoped<IInventoryReader, EfInventoryReader>();

        services.AddScoped<ILookupStore, EfLookupStore>();
        services.AddScoped<LookupItemUseCase>();

        // Scoped: it composes the scoped command service and the scoped idempotency pipeline, which
        // AddPenguinPlankIdempotency registers. Resolved by the endpoints through minimal-API
        // parameter injection, never through a service locator.
        services.AddScoped<StockCommandUseCase>();

        return services;
    }
}
