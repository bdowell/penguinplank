using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Api.Composition;
using PenguinPlank.Application.IdentityAdministration.Authorization;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Route-inventory checks for every Phase B endpoint (requirements 15.1, 15.6 and 15.10): the tests
/// enumerate the host's real <see cref="EndpointDataSource"/> so a newly mapped Phase B route that
/// forgets authorization, the CSRF guard, or the costly rate limit fails here.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class PhaseBRouteInventoryTests
{
    private const string ApiPrefix = "/api/v1/";
    private const string CsrfMarker = "CSRF";

    private static readonly string[] s_phaseBSegments =
    [
        "inventory",
        "production-workflows",
        "production-batches",
        "events",
        "packing-templates",
        "allocations",
        "packing-items",
        "sales",
        "dashboard",
        "search",
    ];

    private static readonly string[] s_ownerOnlyRoutes =
    [
        "POST /api/v1/inventory/adjustments",
        "POST /api/v1/production-workflows",
        "PUT /api/v1/production-workflows/{id:guid}",
        "POST /api/v1/production-batches",
        "POST /api/v1/production-batches/{id:guid}/lines/{lineId:guid}/correction",
        "POST /api/v1/events",
        "PATCH /api/v1/events/{id:guid}",
        "POST /api/v1/events/{id:guid}/allocations",
        "POST /api/v1/allocations/{id:guid}/release",
        "POST /api/v1/events/{id:guid}/reconciliation/resolve-variance",
        "POST /api/v1/sales/{id:guid}/reversal",
    ];

    private static readonly string[] s_costlyRoutes =
    [
        "GET /api/v1/dashboard",
        "GET /api/v1/search",
        "GET /api/v1/events/{id:guid}/reconciliation",
        "POST /api/v1/events/{id:guid}/reconciliation/count",
        "POST /api/v1/events/{id:guid}/reconciliation/resolve-variance",
        "POST /api/v1/events/{id:guid}/close",
    ];

    private static readonly HashSet<string> s_mutatingMethods =
        new(StringComparer.OrdinalIgnoreCase) { "POST", "PUT", "PATCH", "DELETE" };

    private readonly AcceptanceApiFactory _factory;

    public PhaseBRouteInventoryTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void PhaseBRoutes_Inventory_IsNotEmpty()
    {
        var routes = EnumeratePhaseBRoutes();

        Assert.Contains(routes, route => route.Key == "GET /api/v1/inventory/lookup");
        Assert.Contains(routes, route => route.Key == "GET /api/v1/events/{id:guid}/packing-list");
        Assert.Contains(routes, route => route.Key == "POST /api/v1/packing-items/{id:guid}/pack");
    }

    [Fact]
    public void PhaseBRoutes_Every_RequiresAnAuthorizationPolicy()
    {
        var routes = EnumeratePhaseBRoutes();

        foreach (PhaseBRoute route in routes)
        {
            Assert.False(route.AllowsAnonymous, $"{route.Key} allows anonymous callers.");
            Assert.True(
                route.Policies.Count > 0 && route.Policies.All(policy => !string.IsNullOrWhiteSpace(policy)),
                $"{route.Key} has no named authorization policy.");
            Assert.Contains(
                route.Policies,
                policy => policy is AuthorizationPolicyNames.StaffOrOwner or AuthorizationPolicyNames.OwnerOnly);
        }
    }

    [Fact]
    public void PhaseBRoutes_OwnerOnlyOperations_RequireTheOwnerPolicy()
    {
        var routes = EnumeratePhaseBRoutes();

        foreach (string key in s_ownerOnlyRoutes)
        {
            PhaseBRoute route = Assert.Single(routes, candidate => candidate.Key == key);
            Assert.Contains(AuthorizationPolicyNames.OwnerOnly, route.Policies);
        }
    }

    [Fact]
    public void PhaseBRoutes_CostlyOperations_UseTheCostlyRateLimit()
    {
        var routes = EnumeratePhaseBRoutes();

        foreach (string key in s_costlyRoutes)
        {
            PhaseBRoute route = Assert.Single(routes, candidate => candidate.Key == key);
            Assert.Equal(RateLimitingOptions.CostlyPolicyName, route.RateLimitPolicy);
        }
    }

    [Fact]
    public async Task PhaseBRoutes_Unauthenticated_AreRejectedAsync()
    {
        using HttpClient anonymous = _factory.CreateApiClient();

        foreach (PhaseBRoute route in EnumeratePhaseBRoutes())
        {
            using HttpRequestMessage request = BuildRequest(route, withJsonBody: true);
            using HttpResponseMessage response = await anonymous.SendAsync(request);

            Assert.True(
                response.StatusCode == HttpStatusCode.Unauthorized,
                $"{route.Key} returned {(int)response.StatusCode} to an anonymous caller.");
        }
    }

    [Fact]
    public async Task PhaseBMutatingRoutes_WithoutCsrfToken_AreRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        var mutating = EnumeratePhaseBRoutes().Where(route => route.IsMutating).ToList();
        Assert.NotEmpty(mutating);

        foreach (PhaseBRoute route in mutating)
        {
            using HttpRequestMessage request = BuildRequest(route, withJsonBody: true);
            using HttpResponseMessage response = await owner.SendAsync(request);
            string body = await response.Content.ReadAsStringAsync();

            Assert.True(
                response.StatusCode == HttpStatusCode.BadRequest && body.Contains(CsrfMarker, StringComparison.Ordinal),
                $"{route.Key} did not reject a request without a CSRF token: {(int)response.StatusCode} {body}");
        }
    }

    private static HttpRequestMessage BuildRequest(PhaseBRoute route, bool withJsonBody)
    {
        string uri = Regex.Replace(route.Pattern, @"\{[^}]+\}", _ => Guid.NewGuid().ToString());
        HttpRequestMessage request = new(new HttpMethod(route.Method), uri);
        if (withJsonBody && route.IsMutating)
        {
            // A body shaped like the route's contract lets the request reach the handler, where the
            // CSRF guard runs before any other work; an unbindable body would be rejected earlier.
            request.Content = route.BodyType is null
                ? JsonContent.Create(new { })
                : JsonContent.Create(BuildExampleValue(route.BodyType, 0));
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            request.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
        }

        return request;
    }

    private static object? BuildExampleValue(Type type, int depth)
    {
        Type target = Nullable.GetUnderlyingType(type) ?? type;

        if (target == typeof(string))
        {
            return "example";
        }

        if (target == typeof(Guid))
        {
            return Guid.NewGuid();
        }

        if (target == typeof(bool))
        {
            return false;
        }

        if (target.IsEnum)
        {
            return Convert.ToInt32(Enum.GetValues(target).GetValue(0), System.Globalization.CultureInfo.InvariantCulture);
        }

        if (target == typeof(DateTime) || target == typeof(DateTimeOffset))
        {
            return "2030-01-01T00:00:00Z";
        }

        if (target == typeof(DateOnly))
        {
            return "2030-01-01";
        }

        if (target == typeof(TimeOnly))
        {
            return "10:00:00";
        }

        if (target.IsPrimitive || target == typeof(decimal))
        {
            return 1;
        }

        if (target != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(target))
        {
            return Array.Empty<object>();
        }

        Dictionary<string, object?> values = [];
        if (depth > 4)
        {
            return values;
        }

        foreach (System.Reflection.PropertyInfo property in target.GetProperties())
        {
            values[property.Name] = BuildExampleValue(property.PropertyType, depth + 1);
        }

        return values;
    }

    private List<PhaseBRoute> EnumeratePhaseBRoutes()
    {
        List<PhaseBRoute> routes = [];
        foreach (EndpointDataSource dataSource in _factory.Services.GetServices<EndpointDataSource>())
        {
            foreach (RouteEndpoint endpoint in dataSource.Endpoints.OfType<RouteEndpoint>())
            {
                string pattern = "/" + endpoint.RoutePattern.RawText!.TrimStart('/').TrimEnd('/');
                if (!IsPhaseBPattern(pattern))
                {
                    continue;
                }

                IReadOnlyList<string> methods =
                    endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
                foreach (string method in methods)
                {
                    routes.Add(new PhaseBRoute(
                        method.ToUpperInvariant(),
                        pattern,
                        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                            .Select(data => data.Policy ?? string.Empty)
                            .ToList(),
                        endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null,
                        endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName,
                        endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IAcceptsMetadata>()?.RequestType));
                }
            }
        }

        return routes;
    }

    private static bool IsPhaseBPattern(string pattern)
    {
        if (!pattern.StartsWith(ApiPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        string segment = pattern[ApiPrefix.Length..].Split('/')[0];
        return s_phaseBSegments.Contains(segment, StringComparer.Ordinal);
    }

    private sealed record PhaseBRoute(
        string Method,
        string Pattern,
        IReadOnlyList<string> Policies,
        bool AllowsAnonymous,
        string? RateLimitPolicy,
        Type? BodyType)
    {
        public string Key => $"{Method} {Pattern}";

        public bool IsMutating => s_mutatingMethods.Contains(Method);
    }
}
