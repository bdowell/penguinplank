using PenguinPlank.Application.Markets;
using PenguinPlank.Infrastructure.Markets;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers the Packing_List read model. Everything is scoped because the reader captures the scoped context.</summary>
public static class PackingListServiceCollectionExtensions
{
    /// <summary>Registers the Packing_List reader and use case.</summary>
    /// <param name="services">The service collection to populate.</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddPenguinPlankPackingList(this IServiceCollection services)
    {
        System.ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IPackingListReader, EfPackingListReader>();
        services.AddScoped<GetPackingListUseCase>();
        return services;
    }
}
