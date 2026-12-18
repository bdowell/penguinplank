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

        // Register IMAP client based on environment and credential availability
        // Real MailKit client is used when explicitly enabled (credential file exists and not in dev mode)
        // Fake client is used in Development or when credentials are not configured (Requirement 16.1-16.2)
        string credentialPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PenguinPlank",
            "willaphant-mailbox.json");

        bool hasCredentials = File.Exists(credentialPath);
        bool useRealClient = hasCredentials && !environment.IsDevelopment();

        if (useRealClient)
        {
            services.AddScoped<IWillaphantImapClient, MailKitWillaphantImapClient>();
        }
        else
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
