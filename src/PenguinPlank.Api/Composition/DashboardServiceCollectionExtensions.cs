using PenguinPlank.Application.Dashboard;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Dashboard;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers the Phase B dashboard services.</summary>
/// <remarks>
/// Everything is scoped because the reader captures the scoped <c>PenguinPlankDbContext</c> (coding-standards §2). It
/// assumes <c>AddPenguinPlankCatalog</c> has registered the <see cref="TimeProvider"/>.
/// </remarks>
public static class DashboardServiceCollectionExtensions
{
    /// <summary>Registers the dashboard reader and use case.</summary>
    /// <param name="services">The service collection to populate.</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddPenguinPlankDashboard(this IServiceCollection services)
    {
        System.ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IDashboardReader>(provider => new EfDashboardReader(
            provider.GetRequiredService<Infrastructure.Persistence.PenguinPlankDbContext>(),
            System.TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId)));
        services.AddScoped<BuildDashboardUseCase>();

        // Search (task 12.3) shares the dashboard composition: scoped for the same reason.
        services.AddScoped<ISearchReader, EfSearchReader>();
        services.AddScoped<SearchUseCase>();
        return services;
    }
}
