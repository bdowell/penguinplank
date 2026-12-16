using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Infrastructure.ShopifySync;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers Shopify sync and inventory update services.</summary>
public static class ShopifySyncServiceCollectionExtensions
{
    /// <summary>Adds the Shopify sync services.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The server configuration, which also holds the access tokens.</param>
    /// <returns>The same collection, for chaining.</returns>
    public static IServiceCollection AddShopifySync(this IServiceCollection services, IConfiguration configuration)
    {
        System.ArgumentNullException.ThrowIfNull(services);
        System.ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<ShopifyAdminOptions>()
            .Bind(configuration.GetSection(ShopifyAdminOptions.SectionName))
            .Validate(options => options.IsValid(), "Shopify options require a default API version and non-negative retry and positive timeout values.");

        // The token provider reads server configuration; no token is stored in the database.
        // Short-lived tokens requested with client credentials live in the app-wide cache between requests.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ShopifyAccessTokenCache>();
        services
            .AddHttpClient<IShopifyAccessTokenProvider, ConfigurationShopifyAccessTokenProvider>((provider, client) =>
                client.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<ShopifyAdminOptions>>().Value.RequestTimeoutSeconds))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        services
            .AddHttpClient<IShopifyAdminClient, ShopifyGraphQlClient>((provider, client) =>
                client.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<ShopifyAdminOptions>>().Value.RequestTimeoutSeconds))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        services
            .AddHttpClient<IShopifyInventoryWriter, ShopifyGraphQlClient>((provider, client) =>
                client.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<ShopifyAdminOptions>>().Value.RequestTimeoutSeconds))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services
            .AddHttpClient<PenguinPlank.Application.Fulfillment.IShopifyOrderReader, ShopifyGraphQlClient>((provider, client) =>
                client.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<ShopifyAdminOptions>>().Value.RequestTimeoutSeconds))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<PenguinPlank.Application.Fulfillment.IShopifyCommitmentContextStore, PenguinPlank.Infrastructure.Fulfillment.EfShopifyCommitmentContextStore>();
        services.AddScoped<PenguinPlank.Application.Fulfillment.ReadShopifyCommitmentsUseCase>();
        services
            .AddHttpClient<IShopifyOpenOrderReader, ShopifyGraphQlClient>((provider, client) =>
                client.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<ShopifyAdminOptions>>().Value.RequestTimeoutSeconds))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<IShopifyOrderStore, EfShopifyOrderStore>();
        services.AddScoped<ShopifyOrderService>();
        services.AddScoped<IShopifySyncStore, EfShopifySyncStore>();
        services.AddScoped<IShopifyInventoryTargetStore, EfShopifyInventoryTargetStore>();
        services.AddScoped<IImportPreviewCreator, ImportPreviewCreator>();
        services.AddScoped<SyncShopifyCatalogUseCase>();
        services.AddScoped<UpdateShopifyInventoryUseCase>();

        // Without a database there is nothing to sync into; skip the loop so a build-only host starts.
        if (!string.IsNullOrWhiteSpace(
                configuration.GetConnectionString(ServiceCollectionExtensions.DatabaseConnectionName)))
        {
            services.AddHostedService<PenguinPlank.Api.Workers.ShopifyOrderSyncHostedService>();
        }

        return services;
    }
}
