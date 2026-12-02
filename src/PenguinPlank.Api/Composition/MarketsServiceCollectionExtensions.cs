using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers the Phase B market services.</summary>
/// <remarks>
/// Everything is scoped because the store and reader capture the scoped <c>PenguinPlankDbContext</c>
/// (coding-standards §2). It assumes <c>AddPenguinPlankCatalog</c> has registered the identifier generator and
/// clock, <c>AddPenguinPlankConcurrency</c> the concurrency executor, and that the idempotency pipeline is
/// registered.
/// </remarks>
public static class MarketsServiceCollectionExtensions
{
    /// <summary>Registers the Event reader, store and use cases.</summary>
    /// <param name="services">The service collection to populate.</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddPenguinPlankMarkets(this IServiceCollection services)
    {
        System.ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IEventStore, EfEventStore>();
        services.AddScoped<IEventReader>(provider => new EfEventReader(
            provider.GetRequiredService<PenguinPlankDbContext>(),
            TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId)));
        services.AddScoped<CreateEventUseCase>();
        services.AddScoped<EditEventUseCase>();
        services.AddScoped<ChangeEventStatusUseCase>();

        // Packing templates and the Event packing-plan copy (task 8.4).
        services.AddScoped<IPackingTemplateStore, EfPackingTemplateStore>();
        services.AddScoped<IPackingTemplateReader, EfPackingTemplateReader>();
        services.AddScoped<IEventPackingPlanStore, EfEventPackingPlanStore>();
        services.AddScoped<IEventPackingReader, EfEventPackingReader>();
        services.AddScoped<CreatePackingTemplateUseCase>();
        services.AddScoped<CreatePackingPlanUseCase>();

        // Event allocations (task 8.5).
        services.AddScoped<IAllocationStore, EfAllocationStore>();
        services.AddScoped<IEventAllocationReader, EfEventAllocationReader>();
        services.AddScoped<CreateAllocationUseCase>();
        services.AddScoped<ReleaseAllocationUseCase>();

        // Packing, returning stock and canceling (task 8.6). The pack and return use cases move stock through
        // IStockCommandService, which InventoryServiceCollectionExtensions registers.
        services.AddScoped<IPackingStore, EfPackingStore>();
        services.AddScoped<IEventStockStore, EfEventStockStore>();
        services.AddScoped<PackEventItemUseCase>();
        services.AddScoped<CheckPackingItemUseCase>();
        services.AddScoped<ReturnEventStockUseCase>();
        services.AddScoped<CancelEventUseCase>();

        return services;
    }
}
