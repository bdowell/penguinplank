using Microsoft.Extensions.Options;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Infrastructure.Marketing;

namespace PenguinPlank.Api.Composition;

/// <summary>Registers the content planner: its validated options, boundaries and use cases.</summary>
/// <remarks>
/// The readers and the draft store capture the scoped <c>PenguinPlankDbContext</c>, so they and the services that use them
/// are scoped. The photo store holds only validated options and the key generator, so it is a singleton. It assumes
/// <c>AddPenguinPlankMediaStorage</c> registered the file store options, key generator and <c>IFileStore</c>, and that the
/// catalog, concurrency, idempotency, inventory and fulfillment registrations are present.
/// </remarks>
public static class SocialPlannerServiceCollectionExtensions
{
    /// <summary>Registers the planner services and binds <c>SocialPlanner</c> configuration to <see cref="SocialPlannerOptions"/>.</summary>
    /// <param name="services">The service collection to populate.</param>
    /// <param name="configuration">The configuration to read the <c>SocialPlanner</c> section from.</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static IServiceCollection AddPenguinPlankSocialPlanner(this IServiceCollection services, IConfiguration configuration)
    {
        System.ArgumentNullException.ThrowIfNull(services);
        System.ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<SocialPlannerOptions>()
            .Bind(configuration.GetSection(SocialPlannerOptions.SectionName))
            .Validate(
                options => options.Validate().IsSuccess,
                $"SocialPlanner:StockFreshnessHours must be between {SocialPlannerOptions.MinimumStockFreshnessHours} and {SocialPlannerOptions.MaximumStockFreshnessHours}.")
            .ValidateOnStart();

        // Application takes the plain, validated object rather than IOptions.
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<SocialPlannerOptions>>().Value);

        services.AddSingleton<ISocialPhotoStore, LocalSocialPhotoStore>();
        services.AddScoped<ISocialSourceReader, EfSocialSourceReader>();
        services.AddScoped<ISocialLibraryPhotoReader, EfSocialLibraryPhotoReader>();
        services.AddScoped<ISocialDraftStore, EfSocialDraftStore>();
        services.AddScoped<SocialAvailabilityService>();
        services.AddScoped<SocialDraftService>();

        return services;
    }
}
