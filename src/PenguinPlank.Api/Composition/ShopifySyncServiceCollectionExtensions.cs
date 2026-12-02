using Microsoft.Extensions.Options;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Infrastructure.ShopifySync;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers the read-only Shopify sync: options, the GraphQL client, the token provider, and the use case.</summary>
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
        services.AddSingleton<IShopifyAccessTokenProvider, ConfigurationShopifyAccessTokenProvider>();

        services
            .AddHttpClient<IShopifyAdminClient, ShopifyGraphQlClient>((provider, client) =>
                client.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<ShopifyAdminOptions>>().Value.RequestTimeoutSeconds));

        services.AddScoped<IShopifySyncStore, EfShopifySyncStore>();
        services.AddScoped<IImportPreviewCreator, ImportPreviewCreator>();
        services.AddScoped<SyncShopifyCatalogUseCase>();
        return services;
    }
}
