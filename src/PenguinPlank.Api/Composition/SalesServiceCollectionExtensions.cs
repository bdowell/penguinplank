using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Sales;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers the Phase B sales services.</summary>
/// <remarks>
/// Everything is scoped because the store and reader capture the scoped <c>PenguinPlankDbContext</c>
/// (coding-standards §2). It assumes <c>AddPenguinPlankCatalog</c> has registered the identifier generator and clock,
/// <c>AddPenguinPlankInventory</c> the stock command service and the transaction runner, and that the idempotency
/// pipeline is registered.
/// </remarks>
public static class SalesServiceCollectionExtensions
{
    /// <summary>Registers the sale, return, and reversal stores, readers, and use cases.</summary>
    /// <param name="services">The service collection to populate.</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddPenguinPlankSales(this IServiceCollection services)
    {
        System.ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<ISaleStore, EfSaleStore>();
        services.AddScoped<ISaleReader, EfSaleReader>();
        services.AddScoped<RecordSaleUseCase>();
        services.AddScoped<ISaleReturnStore, EfSaleReturnStore>();
        services.AddScoped<ISaleReturnReader, EfSaleReturnReader>();
        services.AddScoped<ISaleReversalStore, EfSaleReversalStore>();
        services.AddScoped<ISaleReversalReader, EfSaleReversalReader>();
        services.AddScoped<IEventReconciliationStore, EfEventReconciliationStore>();
        services.AddScoped<GetEventReconciliationUseCase>();
        services.AddScoped<RecordEventCountUseCase>();
        services.AddScoped<ResolveEventVarianceUseCase>();
        services.AddScoped<CloseEventUseCase>();
        services.AddScoped(provider => new ReverseSaleUseCase(
            provider.GetRequiredService<ISaleReversalStore>(),
            provider.GetRequiredService<IStockCommandService>(),
            provider.GetRequiredService<ITransactionRunner>(),
            provider.GetRequiredService<IdempotencyPipeline>(),
            provider.GetRequiredService<TimeProvider>(),
            System.TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId)));
        services.AddScoped(provider => new RecordReturnUseCase(
            provider.GetRequiredService<ISaleReturnStore>(),
            provider.GetRequiredService<IStockCommandService>(),
            provider.GetRequiredService<ITransactionRunner>(),
            provider.GetRequiredService<IdempotencyPipeline>(),
            provider.GetRequiredService<TimeProvider>(),
            System.TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId)));
        return services;
    }
}
