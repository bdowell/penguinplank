using Microsoft.Extensions.DependencyInjection.Extensions;
namespace PenguinPlank.Web.Operations;

/// <summary>Registers the services of the dashboard and workshop board views.</summary>
public static class OperationsServiceCollectionExtensions
{
    /// <summary>Registers the dashboard and workshop services.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddPenguinPlankOperations(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<WorkshopBoardLoader>();
        services.AddScoped<ILineAdvanceService, LineAdvanceService>();
        services.AddScoped<BulkAdvanceRunner>();
        services.AddScoped<IEventChoicesSource, MarketsEventChoicesSource>();
        return services;
    }
}
