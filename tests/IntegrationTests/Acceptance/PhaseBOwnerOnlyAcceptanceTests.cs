using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using CsCheck;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
namespace IntegrationTests.Acceptance;
/// <summary>
/// Property 6 (requirements 2.4, 10.9, 12.6) over the real HTTP pipeline and an isolated SQL Server database: for every
/// Phase B route that the endpoint table marks Owner-only, a signed-in Staff user is answered with 403 for any request
/// body, and no balance, movement, sale, allocation, batch, or audit row changes. The list of routes comes from the host's
/// <see cref="EndpointDataSource"/>, so a newly mapped Owner-only route is swept without editing this test. Staff stock
/// adjustment, sale reversal and variance resolution are the commands the requirements name; the sweep also covers the
/// other Owner-only routes. A Staff close of an Event with a nonzero variance is covered by
/// <c>EventCloseScenarioTests</c>.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class PhaseBOwnerOnlyAcceptanceTests
{
    private const string Password = "Staff!Member#2025";
    private const string ApiPrefix = "/api/v1/";
    private const int BodiesPerRoute = 6;
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;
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

    private static readonly string[] s_namedCommands =
    [
        "POST /api/v1/inventory/adjustments",
        "POST /api/v1/sales/{id:guid}/reversal",
        "POST /api/v1/events/{id:guid}/reconciliation/resolve-variance",
    ];

    private static readonly Regex s_placeholder = new(@"\{[^}]+\}", RegexOptions.None, TimeSpan.FromSeconds(1));
    private readonly AcceptanceApiFactory _factory;

    public PhaseBOwnerOnlyAcceptanceTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void OwnerOnlyRoutes_PhaseB_IncludeTheStockSaleAndVarianceCommands()
    {
        string[] keys = [.. EnumerateOwnerOnlyRoutes().Select(route => route.Key)];
        Assert.All(s_namedCommands, command => Assert.Contains(command, keys));
        Assert.True(keys.Length >= 10, $"Only {keys.Length} Owner-only routes were found.");
    }

    [Fact]
    public async Task OwnerOnlyRoutes_AsStaffWithAnyBody_Return403AndChangeNothingAsync()
    {
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            Password);
        Guid variantId = await SeedVariantAsync(workshopQuantity: 7);
        Guid locationId = await SeedLocationAsync();
        OwnerOnlyRoute[] routes = [.. EnumerateOwnerOnlyRoutes()];
        Snapshot before = await SnapshotAsync(variantId);
        string csrfToken = await AcceptanceApiSession.FetchCsrfTokenAsync(staff);
        Gen<(int Quantity, string Reason)> genBody = Gen.Select(
            Gen.Int[-50, 50],
            Gen.String[Gen.Char.AlphaNumeric, 0, 30],
            (quantity, reason) => (quantity, reason));

        foreach (OwnerOnlyRoute route in routes)
        {
            await genBody.SampleAsync(
                async sample =>
                {
                    (int quantity, string reason) = sample;
                    using HttpRequestMessage request = new(new HttpMethod(route.Method), Uri(route));
                    if (route.IsMutating)
                    {
                        request.Content = JsonContent.Create(
                            new { locationId, variantId, signedQuantity = quantity, quantity, reason, status = "Applied", name = reason });
                        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
                        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
                        request.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
                    }

                    using HttpResponseMessage response = await staff.SendAsync(request);
                    Assert.True(
                        response.StatusCode == HttpStatusCode.Forbidden,
                        $"{route.Key} answered a Staff user with {(int)response.StatusCode}.");
                },
                iter: BodiesPerRoute);
        }

        Assert.Equal(before, await SnapshotAsync(variantId));
    }

    private static string Uri(OwnerOnlyRoute route) => s_placeholder.Replace(route.Pattern, _ => Guid.NewGuid().ToString());

    private static bool IsPhaseBPattern(string pattern) =>
        pattern.StartsWith(ApiPrefix, StringComparison.Ordinal)
        && s_phaseBSegments.Contains(pattern[ApiPrefix.Length..].Split('/')[0], StringComparer.Ordinal);

    private IEnumerable<OwnerOnlyRoute> EnumerateOwnerOnlyRoutes()
    {
        foreach (EndpointDataSource dataSource in _factory.Services.GetServices<EndpointDataSource>())
        {
            foreach (RouteEndpoint endpoint in dataSource.Endpoints.OfType<RouteEndpoint>())
            {
                string pattern = "/" + endpoint.RoutePattern.RawText!.TrimStart('/').TrimEnd('/');
                bool ownerOnly = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                    .Any(data => data.Policy == AuthorizationPolicyNames.OwnerOnly);
                if (!ownerOnly || !IsPhaseBPattern(pattern))
                {
                    continue;
                }

                foreach (string method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [])
                {
                    yield return new OwnerOnlyRoute(method.ToUpperInvariant(), pattern);
                }
            }
        }
    }

    private async Task<Snapshot> SnapshotAsync(Guid variantId)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        return new Snapshot(
            await context.InventoryBalances.Where(balance => balance.VariantId == variantId).SumAsync(balance => balance.Quantity),
            await context.InventoryMovements.CountAsync(),
            await context.Sales.CountAsync(),
            await context.Events.CountAsync(),
            await context.ProductionBatches.CountAsync(),
            await context.ProductionWorkflows.CountAsync(),
            await context.AuditEntries.CountAsync());
    }

    private async Task<Guid> SeedLocationAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var location = new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = $"LOC-{Guid.NewGuid():N}",
            Name = "Shelf",
            Type = LocationType.Workshop,
        };
        context.Locations.Add(location);
        await context.SaveChangesAsync();
        return location.Id;
    }

    private async Task<Guid> SeedVariantAsync(int workshopQuantity)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = "Board",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"SKU-{Guid.NewGuid():N}",
            Name = "Walnut tray",
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        context.InventoryBalances.Add(new InventoryBalance
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            LocationId = s_workshop,
            Quantity = workshopQuantity,
        });
        await context.SaveChangesAsync();
        var movement = new InventoryMovement
        {
            Id = Guid.NewGuid(),
            MovementType = nameof(MovementType.Receipt),
            MovementDate = DateTimeOffset.UtcNow,
            DestinationLocationId = s_workshop,
        };
        context.InventoryMovements.Add(movement);
        context.InventoryMovementLines.Add(new InventoryMovementLine
        {
            Id = Guid.NewGuid(),
            InventoryMovementId = movement.Id,
            VariantId = variant.Id,
            Quantity = workshopQuantity,
        });
        await context.SaveChangesAsync();
        return variant.Id;
    }

    private sealed record OwnerOnlyRoute(string Method, string Pattern)
    {
        public string Key => $"{Method} {Pattern}";

        public bool IsMutating => !HttpMethods.IsGet(Method) && !HttpMethods.IsHead(Method);
    }

    private sealed record Snapshot(
        int VariantQuantity,
        int Movements,
        int Sales,
        int Events,
        int Batches,
        int Workflows,
        int AuditEntries);
}
