using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
namespace IntegrationTests.Acceptance;
/// <summary>
/// Master scenarios 10 and 11 across Phase B (requirements 15.1, 15.2, 18.8): after an Owner has created an Event with
/// fees, stock with a unit cost, a Sale with cost snapshots, a reconciliation, a packing plan, a production batch and a
/// packing template, a Staff user reads <b>every</b> Phase B GET route and no response carries a cost, margin, profit,
/// or fee property, while the Owner reads the same data with the Owner-only fields present. The route list comes from
/// the host's endpoint table, so a new Phase B GET route fails here until it is added to the table of seeded URLs.
/// Unauthenticated rejection of every Phase B route is asserted by
/// <c>PhaseBRouteInventoryTests.PhaseBRoutes_Unauthenticated_AreRejectedAsync</c>. The one fee property a Staff user may
/// see is <c>SaleResponse.FeeTotal</c>, which <see cref="StaffFieldExclusionPolicy.StaffVisibleFeeFields"/> declares.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class PhaseBStaffExclusionAcceptanceTests
{
    private const string Password = "Staff!Member#2025";
    private const string ApiPrefix = "/api/v1/";
    private const string EventRoute = "/api/v1/events";
    private const string SalesRoute = "/api/v1/sales";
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

    private static readonly string[] s_forbiddenFragments = ["cost", "margin", "profit", "markup", "fee"];
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);
    private readonly AcceptanceApiFactory _factory;

    public PhaseBStaffExclusionAcceptanceTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PhaseBGetRoutes_AsStaff_ExposeNoCostMarginProfitOrFeePropertyWhileTheOwnerSeesTheOwnerFieldsAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            Password);
        Seed seed = await SeedAsync(owner);
        Dictionary<string, string> urls = UrlsFor(seed);
        string[] getPatterns = [.. EnumerateGetPatterns()];

        Assert.NotEmpty(getPatterns);
        Assert.All(getPatterns, pattern => Assert.True(urls.ContainsKey(pattern), $"GET {pattern} has no seeded URL in this test."));
        HashSet<string> ownerOnlyNamesSeenByOwner = [];
        foreach (string pattern in getPatterns)
        {
            string url = urls[pattern];
            JsonElement staffBody = await GetOkAsync(staff, url);
            JsonElement ownerBody = await GetOkAsync(owner, url);
            Assert.Empty(ForbiddenPropertyNames(staffBody));
            ownerOnlyNamesSeenByOwner.UnionWith(ForbiddenPropertyNames(ownerBody));
        }

        // The Owner reads the same seeded data with the Owner-only fields, so the Staff check above is not vacuous.
        Assert.Contains("applicationFee", ownerOnlyNamesSeenByOwner);
        Assert.Contains("boothFee", ownerOnlyNamesSeenByOwner);
        Assert.Contains("unitCost", ownerOnlyNamesSeenByOwner);
        Assert.Contains("totalCost", ownerOnlyNamesSeenByOwner);
        Assert.Contains("carriedCost", ownerOnlyNamesSeenByOwner);
        Assert.Contains("costSnapshot", ownerOnlyNamesSeenByOwner);
    }

    [Fact]
    public async Task PhaseBSearchAndDashboard_AsStaff_ExposeNoOwnerOnlyEventFieldsAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            Password);
        Seed seed = await SeedAsync(owner);
        JsonElement search = await GetOkAsync(staff, $"/api/v1/search?q={seed.EventToken}");
        JsonElement dashboard = await GetOkAsync(staff, "/api/v1/dashboard");
        Assert.Contains(search.GetProperty("items").EnumerateArray(), item => item.GetProperty("kind").GetString() == "Event" && item.GetProperty("id").GetGuid() == seed.EventId);
        Assert.Empty(ForbiddenPropertyNames(search));
        Assert.Empty(ForbiddenPropertyNames(dashboard));
    }

    private static IEnumerable<string> ForbiddenPropertyNames(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (IsForbidden(property.Name))
                    {
                        yield return property.Name;
                    }

                    foreach (string nested in ForbiddenPropertyNames(property.Value))
                    {
                        yield return nested;
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    foreach (string nested in ForbiddenPropertyNames(item))
                    {
                        yield return nested;
                    }
                }

                break;
        }
    }

    private static bool IsForbidden(string jsonName)
    {
        string propertyName = char.ToUpperInvariant(jsonName[0]) + jsonName[1..];
        bool staffVisible = StaffFieldExclusionPolicy.StaffVisibleFeeFields.Any(
            declared => declared.EndsWith("." + propertyName, StringComparison.Ordinal));
        if (staffVisible)
        {
            return false;
        }

        return StaffFieldExclusionPolicy.IsOwnerOnlyFieldName(propertyName)
            || s_forbiddenFragments.Any(fragment => jsonName.Contains(fragment, StringComparison.OrdinalIgnoreCase));
    }

    private static string ToDate() => new DateOnly(2031, 6, 7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<JsonElement> GetOkAsync(HttpClient client, string url)
    {
        using HttpResponseMessage response = await client.GetAsync(url);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {url} returned {(int)response.StatusCode}: {text}");
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string route, object body)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }

    private static Dictionary<string, string> UrlsFor(Seed seed) =>
        new(StringComparer.Ordinal)
        {
            ["/api/v1/dashboard"] = "/api/v1/dashboard",
            ["/api/v1/search"] = $"/api/v1/search?q={seed.EventToken}",
            ["/api/v1/events"] = EventRoute,
            ["/api/v1/events/{id:guid}"] = $"{EventRoute}/{seed.EventId}",
            ["/api/v1/events/{id:guid}/allocations"] = $"{EventRoute}/{seed.EventId}/allocations",
            ["/api/v1/events/{id:guid}/reconciliation"] = $"{EventRoute}/{seed.EventId}/reconciliation",
            ["/api/v1/events/{id:guid}/packing-items"] = $"{EventRoute}/{seed.EventId}/packing-items",
            ["/api/v1/events/{id:guid}/packing-list"] = $"{EventRoute}/{seed.EventId}/packing-list",
            ["/api/v1/inventory/balances"] = "/api/v1/inventory/balances",
            ["/api/v1/inventory/movements"] = "/api/v1/inventory/movements",
            ["/api/v1/inventory/lookup"] = $"/api/v1/inventory/lookup?code={seed.Sku}",
            ["/api/v1/inventory/available-stock"] = $"/api/v1/inventory/available-stock?variantId={seed.VariantId}",
            ["/api/v1/inventory/workshop-location"] = "/api/v1/inventory/workshop-location",
            ["/api/v1/packing-templates"] = "/api/v1/packing-templates",
            ["/api/v1/packing-templates/{id:guid}"] = $"/api/v1/packing-templates/{seed.TemplateId}",
            ["/api/v1/production-batches"] = "/api/v1/production-batches",
            ["/api/v1/production-batches/{id:guid}"] = $"/api/v1/production-batches/{seed.BatchId}",
            ["/api/v1/production-batches/{id:guid}/lines/{lineId:guid}/history"] =
                $"/api/v1/production-batches/{seed.BatchId}/lines/{seed.BatchLineId}/history",
            ["/api/v1/production-batches/{batchId:guid}/attachments"] = $"/api/v1/production-batches/{seed.BatchId}/attachments",
            ["/api/v1/production-workflows"] = "/api/v1/production-workflows",
            ["/api/v1/production-workflows/{id:guid}"] = $"/api/v1/production-workflows/{seed.WorkflowId}",
            ["/api/v1/sales/{id:guid}"] = $"{SalesRoute}/{seed.SaleId}",
        };

    private IEnumerable<string> EnumerateGetPatterns()
    {
        foreach (EndpointDataSource dataSource in _factory.Services.GetServices<EndpointDataSource>())
        {
            foreach (RouteEndpoint endpoint in dataSource.Endpoints.OfType<RouteEndpoint>())
            {
                string pattern = "/" + endpoint.RoutePattern.RawText!.TrimStart('/').TrimEnd('/');
                IReadOnlyList<string> methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
                if (IsPhaseBPattern(pattern) && methods.Contains("GET", StringComparer.OrdinalIgnoreCase))
                {
                    yield return pattern;
                }
            }
        }
    }

    private static bool IsPhaseBPattern(string pattern) =>
        pattern.StartsWith(ApiPrefix, StringComparison.Ordinal)
        && s_phaseBSegments.Contains(pattern[ApiPrefix.Length..].Split('/')[0], StringComparer.Ordinal);

    private async Task<Seed> SeedAsync(HttpClient owner)
    {
        string token = $"zq{Guid.NewGuid():N}";
        using HttpResponseMessage created = await PostAsync(
            owner,
            EventRoute,
            new
            {
                name = $"{token} market",
                venue = "Pier 39",
                timezone = "America/Los_Angeles",
                start = $"{ToDate()}T09:00:00",
                end = $"{ToDate()}T17:00:00",
                applicationFee = 25m,
                boothFee = 150m,
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Guid eventId;
        using (JsonDocument document = JsonDocument.Parse(await created.Content.ReadAsStringAsync()))
        {
            eventId = document.RootElement.GetProperty("id").GetGuid();
        }

        await using PenguinPlankDbContext context = _factory.CreateContext();
        Guid eventLocation = await context.Locations
            .Where(location => location.Type == LocationType.Event && location.EventId == eventId)
            .Select(location => location.Id)
            .SingleAsync();
        await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Events] SET [Status] = 'InProgress' WHERE [Id] = {eventId}");

        (Guid variantId, string sku) = await SeedVariantAsync(context, token);
        using HttpResponseMessage transfer = await PostAsync(
            owner,
            "/api/v1/inventory/transfers",
            new
            {
                sourceLocationId = s_workshop,
                destinationLocationId = eventLocation,
                lines = new[] { new { variantId, quantity = 5 } },
            });
        Assert.Equal(HttpStatusCode.Created, transfer.StatusCode);
        using HttpResponseMessage sale = await PostAsync(
            owner,
            SalesRoute,
            new
            {
                saleDate = ToDate(),
                channel = "Event",
                eventId,
                paymentMethod = "Cash",
                lines = new[] { new { variantId, quantity = 2, unitPrice = 10m, lineDiscount = 0m, tax = 0m } },
            });
        Assert.Equal(HttpStatusCode.Created, sale.StatusCode);
        Guid saleId;
        using (JsonDocument document = JsonDocument.Parse(await sale.Content.ReadAsStringAsync()))
        {
            saleId = document.RootElement.GetProperty("saleId").GetGuid();
        }

        // Phase B records cost snapshots as unknown, so the Owner-only values are written directly to give the Staff
        // projection something to hide.
        await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Sales] SET [CostSnapshot] = {4m} WHERE [Id] = {saleId}");
        await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE [SaleLines] SET [CostSnapshot] = {4m} WHERE [SaleId] = {saleId}");
        using HttpResponseMessage count = await PostAsync(
            owner,
            $"{EventRoute}/{eventId}/reconciliation/count",
            new { variantId, countedQuantity = 3 });
        Assert.Equal(HttpStatusCode.OK, count.StatusCode);

        context.EventPackingItems.AddRange(
            new EventPackingItem
            {
                Id = Guid.NewGuid(),
                EventId = eventId,
                ReferenceType = PackingItemKindNames.ToStored(PackingItemKind.Product),
                ReferenceId = variantId,
                PlannedQuantity = 5,
                ActualQuantity = 5,
            },
            new EventPackingItem
            {
                Id = Guid.NewGuid(),
                EventId = eventId,
                ReferenceType = PackingItemKindNames.ToStored(PackingItemKind.Consumable),
                DisplayName = "Gift bags",
                PlannedQuantity = 20,
            });
        await context.SaveChangesAsync();

        using HttpResponseMessage template = await PostAsync(
            owner,
            "/api/v1/packing-templates",
            new
            {
                name = $"{token} kit",
                items = new object[]
                {
                    new { kind = "Product", referenceId = variantId, plannedQuantity = 4 },
                    new { kind = "Consumable", displayName = "Gift bags", plannedQuantity = 50 },
                },
            });
        Assert.Equal(HttpStatusCode.Created, template.StatusCode);
        Guid templateId;
        using (JsonDocument document = JsonDocument.Parse(await template.Content.ReadAsStringAsync()))
        {
            templateId = document.RootElement.GetProperty("id").GetGuid();
        }

        (Guid workflowId, Guid batchId, Guid batchLineId) = await SeedBatchAsync(context, variantId);
        return new Seed(token, eventId, saleId, variantId, sku, templateId, workflowId, batchId, batchLineId);
    }

    private static async Task<(Guid VariantId, string Sku)> SeedVariantAsync(PenguinPlankDbContext context, string token)
    {
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = $"{token} board",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"{token}-SKU",
            Name = "Walnut tray",
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);

        // The Workshop balance carries a unit cost, and the seeding receipt carries it on its movement line, so the
        // Owner reads cost fields from the balance and movement endpoints.
        context.InventoryBalances.Add(new InventoryBalance
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            LocationId = s_workshop,
            Quantity = 10,
            UnitCost = 7.25m,
            TotalCost = 72.5m,
        });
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
            Quantity = 10,
            CarriedCost = 7.25m,
        });
        await context.SaveChangesAsync();
        return (variant.Id, variant.Sku);
    }

    private static async Task<(Guid WorkflowId, Guid BatchId, Guid LineId)> SeedBatchAsync(PenguinPlankDbContext context, Guid variantId)
    {
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        WorkflowStage[] stages =
        [
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 1 },
        ];
        var batch = new ProductionBatch
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            VariantId = variantId,
            PlannedQuantity = 10,
            Priority = 1,
            Status = "Planned",
            TargetDate = LocalDateConverter.ToStoredValue(new DateOnly(2031, 6, 1), s_zone),
            WorkflowSnapshot = WorkflowSnapshotJson.Serialize(WorkflowSnapshotPolicy.Capture(workflow, stages)),
        };
        var line = new ProductionBatchLine
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batch.Id,
            VariantId = variantId,
            PlannedQuantity = 10,
            CurrentStageId = stages[0].Id,
            Disposition = BatchCreationPolicy.InitialLineDisposition,
        };
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(stages);
        context.ProductionBatches.Add(batch);
        context.ProductionBatchLines.Add(line);
        await context.SaveChangesAsync();
        return (workflow.Id, batch.Id, line.Id);
    }

    private sealed record Seed(
        string EventToken,
        Guid EventId,
        Guid SaleId,
        Guid VariantId,
        string Sku,
        Guid TemplateId,
        Guid WorkflowId,
        Guid BatchId,
        Guid BatchLineId);
}
