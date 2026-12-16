using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Infrastructure.Wholesale;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers Faire order synchronization services.</summary>
public static class FaireSyncServiceCollectionExtensions
{
    /// <summary>Adds the Faire sync services.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The server configuration.</param>
    /// <returns>The same collection, for chaining.</returns>
    public static IServiceCollection AddFaireSync(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<FaireApiOptions>()
            .Bind(configuration.GetSection(FaireApiOptions.SectionName))
            .Validate(options => options.IsValid(), "Faire options require non-negative sync interval and start delay, and positive timeout.");

        services.TryAddSingleton(TimeProvider.System);

        services
            .AddHttpClient<IFaireBrandApiClient, FaireBrandApiClient>((provider, client) =>
                client.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<FaireApiOptions>>().Value.RequestTimeoutSeconds))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        services.AddScoped<IFaireOrderCatalog, EfFaireOrderCatalog>();
        services.AddScoped<IFaireOrderSync, FaireOrderSyncService>();
        services.AddScoped<ImportFaireOrder>();

        // Without a database there is nothing to sync into; skip the hosted service so a build-only host starts.
        if (!string.IsNullOrWhiteSpace(
                configuration.GetConnectionString(ServiceCollectionExtensions.DatabaseConnectionName)))
        {
            services.AddHostedService<PenguinPlank.Api.Workers.FaireOrderSyncHostedService>();
        }

        return services;
    }
}
