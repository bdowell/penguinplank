using PenguinPlank.Application.Wholesale;
using PenguinPlank.Infrastructure.Wholesale;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers Willaphant email order synchronization services.</summary>
public static class WillaphantSyncServiceCollectionExtensions
{
    /// <summary>Adds the Willaphant sync services.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The server configuration.</param>
    /// <param name="environment">The host environment.</param>
    /// <returns>The same collection, for chaining.</returns>
    public static IServiceCollection AddWillaphantSync(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services
            .AddOptions<WillaphantImapOptions>()
            .Bind(configuration.GetSection(WillaphantImapOptions.SectionName))
            .Validate(options => options.IsValid(), "Willaphant options require a configured mailbox.");

        // Register fake client only in Development; production will use real IMAP client when added.
        if (environment.IsDevelopment())
        {
            services.AddScoped<IWillaphantImapClient, FakeWillaphantImapClient>();
        }

        services.AddScoped<IWillaphantOrderSync, WillaphantOrderSyncService>();

        // Without a database there is nothing to sync into; skip the hosted service so a build-only host starts.
        if (!string.IsNullOrWhiteSpace(
                configuration.GetConnectionString(ServiceCollectionExtensions.DatabaseConnectionName)))
        {
            services.AddHostedService<PenguinPlank.Api.Workers.WillaphantOrderSyncHostedService>();
        }

        return services;
    }
}
