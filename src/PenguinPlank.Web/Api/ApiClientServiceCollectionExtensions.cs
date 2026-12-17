namespace PenguinPlank.Web.Api;

/// <summary>Composition-root registration for the typed API client.</summary>
public static class ApiClientServiceCollectionExtensions
{
    /// <summary>
    /// Registers the same-origin typed API clients. All services are scoped because
    /// <see cref="ApiRequestSender"/> caches the CSRF token for the user's session.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="baseAddress">The application's own origin (the host base address).</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static IServiceCollection AddPenguinPlankApiClient(this IServiceCollection services, Uri baseAddress)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(baseAddress);

        services.AddScoped(_ => new HttpClient { BaseAddress = baseAddress });
        services.AddScoped<IIdempotencyKeyGenerator, GuidIdempotencyKeyGenerator>();
        services.AddScoped<ApiRequestSender>();
        services.AddScoped<IAuthApiClient, AuthApiClient>();
        services.AddScoped<ICatalogApiClient, CatalogApiClient>();
        services.AddScoped<IPieceEditApiClient, CatalogApiClient>();
        services.AddScoped<IImportApiClient, ImportApiClient>();
        services.AddScoped<IShopifyInventoryApiClient, ShopifyInventoryApiClient>();
        services.AddScoped<IIntegrationConnectionsApiClient, IntegrationConnectionsApiClient>();
        services.AddScoped<IInventoryApiClient, InventoryApiClient>();
        services.AddScoped<IProductionApiClient, ProductionApiClient>();
        services.AddScoped<IProductionAttachmentApiClient, ProductionAttachmentApiClient>();
        services.AddScoped<IMarketsApiClient, MarketsApiClient>();
        services.AddScoped<ISalesApiClient, SalesApiClient>();
        services.AddScoped<IReconciliationApiClient, ReconciliationApiClient>();
        services.AddScoped<IDashboardApiClient, DashboardApiClient>();
        services.AddScoped<ICostingApiClient, CostingApiClient>();
        services.AddScoped<IFaireOrderApiClient, FaireOrderApiClient>();
        services.AddScoped<IWillaphantOrderApiClient, WillaphantOrderApiClient>();
        services.AddScoped<IFulfillmentApiClient, FulfillmentApiClient>();
        services.AddScoped<IShopifyOrderApiClient, ShopifyOrderApiClient>();
        services.AddScoped<IBusinessSettingsApiClient, BusinessSettingsApiClient>();
        services.AddScoped<IExpenseApiClient, ExpenseApiClient>();
        services.AddScoped<ISocialDraftApiClient, SocialDraftApiClient>();
        return services;
    }
}
