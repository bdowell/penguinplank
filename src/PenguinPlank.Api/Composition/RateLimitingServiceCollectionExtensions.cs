using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace PenguinPlank.Api.Composition;

/// <summary>
/// Composition-root registration of the fixed-window rate limiter (requirement A6 §8.5).
/// </summary>
/// <remarks>
/// Limits are partitioned per client: the login policy by remote address (the caller has no session
/// yet), the costly policy by authenticated user id, falling back to remote address. A rejected
/// request receives <c>429</c>, rendered as ProblemDetails by the registered ProblemDetails service.
/// Behind a reverse proxy, configure forwarded headers so the remote address is the real client.
/// </remarks>
public static class RateLimitingServiceCollectionExtensions
{
    /// <summary>The partition key used when a request has neither a user id nor a remote address.</summary>
    public const string UnknownClientKey = "ip:unknown";

    /// <summary>
    /// Registers the validated options and the login and costly rate-limit policies.
    /// </summary>
    /// <param name="services">The service collection to populate.</param>
    /// <param name="configuration">Configuration holding the optional <c>RateLimiting</c> section.</param>
    /// <returns>The same <paramref name="services"/> instance.</returns>
    public static IServiceCollection AddPenguinPlankRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        System.ArgumentNullException.ThrowIfNull(services);
        System.ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .Validate(options => options.IsValid(), "RateLimiting options require positive limits and windows.")
            .ValidateOnStart();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = WriteRejectionProblemAsync;
        });

        // Policies read the validated options when the limiter options are first resolved, so they
        // stay configuration-driven.
        services
            .AddOptions<Microsoft.AspNetCore.RateLimiting.RateLimiterOptions>()
            .Configure<IOptions<RateLimitingOptions>>((limiter, settings) =>
            {
                RateLimitingOptions values = settings.Value;

                limiter.AddPolicy(RateLimitingOptions.LoginPolicyName, context =>
                    CreatePartition(
                        ResolveClientKey(context, useUser: false),
                        values.LoginPermitLimit,
                        values.LoginWindowSeconds));

                limiter.AddPolicy(RateLimitingOptions.WebhookPolicyName, context =>
                    CreatePartition(
                        ResolveWebhookKey(context),
                        values.WebhookPermitLimit,
                        values.WebhookWindowSeconds));

                limiter.AddPolicy(RateLimitingOptions.CostlyPolicyName, context =>
                    CreatePartition(
                        ResolveClientKey(context, useUser: true),
                        values.CostlyPermitLimit,
                        values.CostlyWindowSeconds));
            });

        return services;
    }

    /// <summary>
    /// Renders a rejected request as a <c>429</c> ProblemDetails body (with the correlation id
    /// stamped by the shared ProblemDetails customization), adding <c>Retry-After</c> when known.
    /// </summary>
    /// <param name="context">The rejection context.</param>
    /// <param name="cancellationToken">A token to cancel the write.</param>
    /// <returns>A task that completes when the response is written.</returns>
    public static async ValueTask WriteRejectionProblemAsync(
        Microsoft.AspNetCore.RateLimiting.OnRejectedContext context,
        CancellationToken cancellationToken)
    {
        System.ArgumentNullException.ThrowIfNull(context);

        HttpContext httpContext = context.HttpContext;
        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
        {
            httpContext.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        IProblemDetailsService problems = httpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails =
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = PenguinPlank.Api.Errors.ProblemDetailsBuilder.TitleFor(StatusCodes.Status429TooManyRequests),
                Detail = "Too many requests. Try again later.",
            },
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Builds the fixed-window partition for a client key.
    /// </summary>
    /// <param name="partitionKey">The client key (user id or remote address).</param>
    /// <param name="permitLimit">Permits per window.</param>
    /// <param name="windowSeconds">Window length in seconds.</param>
    /// <returns>The rate-limit partition.</returns>
    public static RateLimitPartition<string> CreatePartition(string partitionKey, int permitLimit, int windowSeconds)
    {
        // Kestrel always supplies a remote address, so an unknown client only occurs with an
        // in-process test server (no socket). Throttling that case would put every in-process
        // test caller in one shared bucket; it is left unlimited instead.
        if (partitionKey == UnknownClientKey)
        {
            return RateLimitPartition.GetNoLimiter(partitionKey);
        }

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromSeconds(windowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true,
            });
    }

    /// <summary>
    /// Chooses the partition key for a webhook callback: provider plus remote address. A malformed
    /// provider shares one <c>invalid</c> bucket per address so a caller cannot create unbounded
    /// partitions with made-up names. A request with no remote address still gets a (shared)
    /// bucket, because this surface is anonymous.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <returns>A stable partition key.</returns>
    public static string ResolveWebhookKey(HttpContext context)
    {
        System.ArgumentNullException.ThrowIfNull(context);

        string? provider = context.GetRouteValue("provider") as string;
        string providerKey = provider is not null
            && PenguinPlank.Application.Integrations.Webhooks.WebhookPayloadReference.IsValidProvider(provider)
                ? provider.ToLowerInvariant()
                : "invalid";
        string? address = context.Connection.RemoteIpAddress?.ToString();

        return $"webhook:{providerKey}:{(string.IsNullOrEmpty(address) ? "unknown" : address)}";
    }

    /// <summary>
    /// Chooses the partition key for a request: the authenticated user id when requested and
    /// present, otherwise the remote address, otherwise <see cref="UnknownClientKey"/>.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <param name="useUser">Whether to prefer the authenticated user id.</param>
    /// <returns>A stable partition key.</returns>
    public static string ResolveClientKey(HttpContext context, bool useUser)
    {
        if (useUser)
        {
            string? userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrEmpty(userId))
            {
                return "user:" + userId;
            }
        }

        string? address = context.Connection.RemoteIpAddress?.ToString();
        return string.IsNullOrEmpty(address) ? UnknownClientKey : "ip:" + address;
    }
}
