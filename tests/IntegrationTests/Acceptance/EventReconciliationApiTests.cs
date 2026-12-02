using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of the Event reconciliation endpoints over the real HTTP pipeline and an isolated SQL Server
/// database: ledger-derived per-variant lines, counts and variance, the Owner-only variance resolution that records a
/// Correction movement, the close gate and its Staff rule, the stored record, unchanged remaining stock, closed-Event
/// sale rejection, idempotent retries, and serialized concurrent closes (requirements 12.1 to 12.14, 15.10).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class EventReconciliationApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string EventRoute = "/api/v1/events";
    private const string SalesRoute = "/api/v1/sales";
    private const string InventoryRoute = "/api/v1/inventory";
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;

    private readonly AcceptanceApiFactory _factory;

    public EventReconciliationApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Reconciliation_PackSellDonateCountClose_ReconcilesToTheLedgerAndKeepsRemainingStockAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient staff = await NewStaffAsync();
        (Guid eventId, Guid eventLocation) = await CreateInProgressEventAsync(owner);
        Guid variantId = await SeedVariantAsync(workshopQuantity: 10);
        await TransferAsync(owner, variantId, s_workshop, eventLocation, 10);
        await SellAsync(staff, eventId, variantId, 4);
        await DonateAsync(staff, eventLocation, variantId, 1);

        using HttpResponseMessage preview = await staff.GetAsync($"{EventRoute}/{eventId}/reconciliation");
        string previewText = await preview.Content.ReadAsStringAsync();
        JsonElement previewBody = ParseJson(previewText);

        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.True(preview.Headers.ETag is not null);
        JsonElement line = Assert.Single(previewBody.GetProperty("lines").EnumerateArray());
        Assert.Equal(0, line.GetProperty("openingQuantity").GetInt32());
        Assert.Equal(10, line.GetProperty("transfersIn").GetInt32());
        Assert.Equal(-4, line.GetProperty("sales").GetInt32());
        Assert.Equal(-1, line.GetProperty("donations").GetInt32());
        Assert.Equal(5, line.GetProperty("expectedEndingQuantity").GetInt32());
        Assert.True(!line.TryGetProperty("countedQuantity", out JsonElement notCounted) || notCounted.ValueKind == JsonValueKind.Null);
        Assert.True(line.GetProperty("requiresCount").GetBoolean());
        Assert.False(previewBody.GetProperty("canClose").GetBoolean());
        AssertNoCostText(previewText);
        await using (PenguinPlankDbContext verify = _factory.CreateContext())
        {
            Assert.Equal(5, await QuantityAsync(verify, variantId, eventLocation));
        }

        using HttpResponseMessage count = await PostAsync(staff, $"{EventRoute}/{eventId}/reconciliation/count", new { variantId, countedQuantity = 5 });
        JsonElement counted = await ReadJsonAsync(count);
        Assert.Equal(HttpStatusCode.OK, count.StatusCode);
        Assert.Equal(0, Assert.Single(counted.GetProperty("lines").EnumerateArray()).GetProperty("variance").GetInt32());
        Assert.True(counted.GetProperty("canClose").GetBoolean());

        using HttpResponseMessage close = await PostAsync(staff, $"{EventRoute}/{eventId}/close", null);
        JsonElement closed = await ReadJsonAsync(close);

        Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        Assert.Equal("Closed", closed.GetProperty("status").GetString());
        JsonElement remaining = Assert.Single(closed.GetProperty("remainingStock").EnumerateArray());
        Assert.Equal(5, remaining.GetProperty("quantity").GetInt32());
        await using (PenguinPlankDbContext verify = _factory.CreateContext())
        {
            Assert.Equal("Closed", await verify.Events.Where(candidate => candidate.Id == eventId).Select(candidate => candidate.Status).SingleAsync());
            EventReconciliation reconciliation = await verify.EventReconciliations.SingleAsync(candidate => candidate.EventId == eventId);
            EventReconciliationLine stored = await verify.EventReconciliationLines.SingleAsync(candidate => candidate.EventReconciliationId == reconciliation.Id);
            Assert.Equal(
                (variantId, 0, 10, -4, -1, 5, 5, 0),
                (stored.VariantId, stored.OpeningQuantity, stored.TransfersInQuantity, stored.SalesQuantity, stored.DonationsQuantity, stored.ExpectedEndingQuantity, stored.CountedQuantity, stored.Variance));
            Assert.Equal(5, reconciliation.ExpectedTotal);

            // Closing neither creates stock nor returns it to the workshop (requirements 12.8, 12.9).
            Assert.Equal(5, await QuantityAsync(verify, variantId, eventLocation));
            Assert.Equal(0, await QuantityAsync(verify, variantId, s_workshop));
            Assert.Equal(await LedgerBalanceAsync(verify, variantId, eventLocation), stored.ExpectedEndingQuantity);
            Assert.False(await verify.InventoryMovements.AnyAsync(movement => movement.MovementType == "Correction" && movement.DestinationLocationId == eventLocation));
            Assert.True(await verify.AuditEntries.AnyAsync(entry => entry.EntityId == reconciliation.Id && entry.ActorId != Guid.Empty));
        }

        using HttpResponseMessage lateSale = await PostSaleAsync(staff, eventId, variantId, 1);
        using HttpResponseMessage lateCount = await PostAsync(staff, $"{EventRoute}/{eventId}/reconciliation/count", new { variantId, countedQuantity = 5 });
        using HttpResponseMessage afterClose = await staff.GetAsync($"{EventRoute}/{eventId}/reconciliation");
        Assert.Equal(HttpStatusCode.Conflict, lateSale.StatusCode);
        Assert.Contains("EventClosed", await lateSale.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, lateCount.StatusCode);
        Assert.Equal(5, Assert.Single((await ReadJsonAsync(afterClose)).GetProperty("lines").EnumerateArray()).GetProperty("countedQuantity").GetInt32());
    }

    [Fact]
    public async Task Reconciliation_NonzeroVariance_BlocksCloseUntilTheOwnerResolvesItWithACorrectionAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient staff = await NewStaffAsync();
        (Guid eventId, Guid eventLocation) = await CreateInProgressEventAsync(owner);
        Guid variantId = await SeedVariantAsync(workshopQuantity: 10);
        await TransferAsync(owner, variantId, s_workshop, eventLocation, 10);
        await SellAsync(staff, eventId, variantId, 5);
        string countRoute = $"{EventRoute}/{eventId}/reconciliation/count";
        string resolveRoute = $"{EventRoute}/{eventId}/reconciliation/resolve-variance";

        using HttpResponseMessage count = await PostAsync(staff, countRoute, new { variantId, countedQuantity = 3 });
        JsonElement line = Assert.Single((await ReadJsonAsync(count)).GetProperty("lines").EnumerateArray());
        Assert.Equal(-2, line.GetProperty("variance").GetInt32());
        Assert.False(line.GetProperty("isResolved").GetBoolean());

        using HttpResponseMessage staffClose = await PostAsync(staff, $"{EventRoute}/{eventId}/close", null);
        using HttpResponseMessage ownerCloseUnresolved = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null);
        using HttpResponseMessage staffResolve = await PostAsync(staff, resolveRoute, new { variantId, reason = "lost" });
        using HttpResponseMessage noReason = await PostAsync(owner, resolveRoute, new { variantId, reason = "  " });

        Assert.Equal(HttpStatusCode.Forbidden, staffClose.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, ownerCloseUnresolved.StatusCode);
        Assert.Contains("VarianceUnresolved", await ownerCloseUnresolved.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, staffResolve.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        await using (PenguinPlankDbContext unchanged = _factory.CreateContext())
        {
            Assert.Equal("InProgress", await unchanged.Events.Where(candidate => candidate.Id == eventId).Select(candidate => candidate.Status).SingleAsync());
            Assert.Equal(5, await QuantityAsync(unchanged, variantId, eventLocation));
            Assert.False(await unchanged.InventoryMovements.AnyAsync(movement => movement.MovementType == "Correction" && movement.SourceLocationId == eventLocation));
        }

        using HttpResponseMessage resolve = await PostAsync(owner, resolveRoute, new { variantId, reason = "Two boards lost at the market" });
        JsonElement resolved = await ReadJsonAsync(resolve);

        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
        JsonElement resolvedLine = Assert.Single(resolved.GetProperty("lines").EnumerateArray());
        Assert.True(resolvedLine.GetProperty("isResolved").GetBoolean());
        Assert.Equal(-2, resolvedLine.GetProperty("variance").GetInt32());
        Assert.Equal(-2, resolvedLine.GetProperty("corrections").GetInt32());
        Assert.Equal("Two boards lost at the market", resolvedLine.GetProperty("resolutionReason").GetString());
        Assert.True(resolved.GetProperty("canClose").GetBoolean());

        using HttpResponseMessage staffCloseAfter = await PostAsync(staff, $"{EventRoute}/{eventId}/close", null);
        using HttpResponseMessage ownerClose = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null);
        Assert.Equal(HttpStatusCode.Forbidden, staffCloseAfter.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ownerClose.StatusCode);
        Assert.Equal(3, Assert.Single((await ReadJsonAsync(ownerClose)).GetProperty("remainingStock").EnumerateArray()).GetProperty("quantity").GetInt32());

        await using PenguinPlankDbContext verify = _factory.CreateContext();
        InventoryMovement correction = await verify.InventoryMovements.SingleAsync(
            movement => movement.MovementType == "Correction" && movement.SourceLocationId == eventLocation);
        Assert.NotNull(correction.ActorId);
        Assert.Contains("Two boards lost at the market", correction.Reason, StringComparison.Ordinal);
        Assert.Equal(2, await verify.InventoryMovementLines.Where(line => line.InventoryMovementId == correction.Id).Select(line => line.Quantity).SingleAsync());
        Assert.Equal(3, await QuantityAsync(verify, variantId, eventLocation));
        EventReconciliation reconciliation = await verify.EventReconciliations.SingleAsync(candidate => candidate.EventId == eventId);
        Assert.Contains(reconciliation.Id.ToString("D"), correction.Reason, StringComparison.Ordinal);
        EventReconciliationLine stored = await verify.EventReconciliationLines.SingleAsync(candidate => candidate.EventReconciliationId == reconciliation.Id);
        Assert.Equal((3, 3, -2, -2), (stored.ExpectedEndingQuantity, stored.CountedQuantity, stored.Variance, stored.CorrectionsQuantity));
        Assert.Equal("Two boards lost at the market", stored.VarianceResolutionReason);
        Assert.NotNull(stored.VarianceResolvedBy);
        Assert.Equal(await LedgerBalanceAsync(verify, variantId, eventLocation), stored.ExpectedEndingQuantity);
    }

    [Fact]
    public async Task Reconciliation_SurplusVariance_IsResolvedWithAPositiveCorrectionAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid eventId, Guid eventLocation) = await CreateInProgressEventAsync(owner);
        Guid variantId = await SeedVariantAsync(workshopQuantity: 4);
        await TransferAsync(owner, variantId, s_workshop, eventLocation, 4);

        using HttpResponseMessage count = await PostAsync(owner, $"{EventRoute}/{eventId}/reconciliation/count", new { variantId, countedQuantity = 6 });
        using HttpResponseMessage resolve = await PostAsync(owner, $"{EventRoute}/{eventId}/reconciliation/resolve-variance", new { variantId, reason = "Found two extra" });
        using HttpResponseMessage close = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null);

        Assert.Equal(HttpStatusCode.OK, count.StatusCode);
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(6, await QuantityAsync(verify, variantId, eventLocation));
        Assert.Equal(6, await LedgerBalanceAsync(verify, variantId, eventLocation));
    }

    [Fact]
    public async Task Reconciliation_ExpectedStockNeverCounted_RefusesTheCloseAndLeavesTheStatusAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid eventId, Guid eventLocation) = await CreateInProgressEventAsync(owner);
        Guid variantId = await SeedVariantAsync(workshopQuantity: 2);
        await TransferAsync(owner, variantId, s_workshop, eventLocation, 2);

        using HttpResponseMessage close = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null);

        Assert.Equal(HttpStatusCode.Conflict, close.StatusCode);
        Assert.Contains("VarianceUnresolved", await close.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal("InProgress", await verify.Events.Where(candidate => candidate.Id == eventId).Select(candidate => candidate.Status).SingleAsync());
        Assert.False(await verify.EventReconciliations.AnyAsync(candidate => candidate.EventId == eventId));
    }

    [Fact]
    public async Task Reconciliation_EventNotInProgress_CannotCloseAndUnknownEventIsNotFoundAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid eventId, _) = await CreateEventAsync(owner);

        using HttpResponseMessage planned = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null);
        using HttpResponseMessage unknownRead = await owner.GetAsync($"{EventRoute}/{Guid.NewGuid()}/reconciliation");
        using HttpResponseMessage unknownClose = await PostAsync(owner, $"{EventRoute}/{Guid.NewGuid()}/close", null);
        using HttpResponseMessage noKey = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null, key: null);
        using HttpClient anonymous = _factory.CreateApiClient();
        using HttpResponseMessage unauthenticated = await anonymous.GetAsync($"{EventRoute}/{eventId}/reconciliation");

        Assert.Equal(HttpStatusCode.Conflict, planned.StatusCode);
        Assert.Contains("IllegalStateTransition", await planned.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, unknownRead.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownClose.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
    }

    [Fact]
    public async Task Reconciliation_RetriesWithTheSameKey_ReplayWithoutASecondWriteAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid eventId, Guid eventLocation) = await CreateInProgressEventAsync(owner);
        Guid variantId = await SeedVariantAsync(workshopQuantity: 5);
        await TransferAsync(owner, variantId, s_workshop, eventLocation, 5);
        string countKey = Guid.NewGuid().ToString();
        string resolveKey = Guid.NewGuid().ToString();
        string closeKey = Guid.NewGuid().ToString();
        object countBody = new { variantId, countedQuantity = 4 };
        object resolveBody = new { variantId, reason = "One broke" };

        using HttpResponseMessage count1 = await PostAsync(owner, $"{EventRoute}/{eventId}/reconciliation/count", countBody, countKey);
        using HttpResponseMessage count2 = await PostAsync(owner, $"{EventRoute}/{eventId}/reconciliation/count", countBody, countKey);
        using HttpResponseMessage resolve1 = await PostAsync(owner, $"{EventRoute}/{eventId}/reconciliation/resolve-variance", resolveBody, resolveKey);
        using HttpResponseMessage resolve2 = await PostAsync(owner, $"{EventRoute}/{eventId}/reconciliation/resolve-variance", resolveBody, resolveKey);
        using HttpResponseMessage resolveChanged = await PostAsync(owner, $"{EventRoute}/{eventId}/reconciliation/resolve-variance", new { variantId, reason = "Other" }, resolveKey);
        using HttpResponseMessage close1 = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null, closeKey);
        using HttpResponseMessage close2 = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null, closeKey);

        Assert.All([count1, count2, resolve1, resolve2, close1, close2], response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(HttpStatusCode.Conflict, resolveChanged.StatusCode);
        Assert.Contains("IdempotencyConflict", await resolveChanged.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.MovementType == "Correction" && movement.SourceLocationId == eventLocation));
        Assert.Equal(1, await verify.EventReconciliations.CountAsync(candidate => candidate.EventId == eventId));
        Assert.Equal(4, await QuantityAsync(verify, variantId, eventLocation));
    }

    [Fact]
    public async Task Reconciliation_ConcurrentClosesWithDifferentKeys_CloseExactlyOnceAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid eventId, Guid eventLocation) = await CreateInProgressEventAsync(owner);
        Guid variantId = await SeedVariantAsync(workshopQuantity: 3);
        await TransferAsync(owner, variantId, s_workshop, eventLocation, 3);
        using HttpResponseMessage count = await PostAsync(owner, $"{EventRoute}/{eventId}/reconciliation/count", new { variantId, countedQuantity = 3 });
        Assert.Equal(HttpStatusCode.OK, count.StatusCode);

        HttpResponseMessage[] responses = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => PostAsync(owner, $"{EventRoute}/{eventId}/close", null)));

        try
        {
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
            Assert.Equal(3, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
            await using PenguinPlankDbContext verify = _factory.CreateContext();
            Assert.Equal(1, await verify.EventReconciliations.CountAsync(candidate => candidate.EventId == eventId));
            Assert.Equal(1, await verify.EventReconciliationLines.CountAsync(line => line.VariantId == variantId));
        }
        finally
        {
            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public void Reconciliation_Routes_AreRateLimited()
    {
        IEnumerable<RouteEndpoint> endpoints = _factory.Services
            .GetRequiredService<EndpointDataSource>()
            .Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.Contains("/reconciliation", StringComparison.Ordinal) == true
                || endpoint.RoutePattern.RawText?.EndsWith("/close", StringComparison.Ordinal) == true);

        RouteEndpoint[] routes = [.. endpoints];

        Assert.Equal(4, routes.Length);
        Assert.All(
            routes,
            endpoint => Assert.Equal(
                "costly",
                endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName));
    }

    private static string ToDate() => new DateOnly(2031, 6, 7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static JsonElement ParseJson(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        ParseJson(await response.Content.ReadAsStringAsync());

    private static void AssertNoCostText(string json)
    {
        foreach (string name in new[] { "cost", "margin", "profit" })
        {
            Assert.DoesNotContain(name, json, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string route, object? body, string? key = "")
    {
        using HttpRequestMessage request = new(HttpMethod.Post, route);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        string? resolved = key is null ? null : key.Length == 0 ? Guid.NewGuid().ToString() : key;
        if (resolved is not null)
        {
            request.Headers.Add("Idempotency-Key", resolved);
        }

        return await client.SendAsync(request);
    }

    private static async Task TransferAsync(HttpClient client, Guid variantId, Guid source, Guid destination, int quantity)
    {
        using HttpResponseMessage response = await PostAsync(
            client,
            $"{InventoryRoute}/transfers",
            new
            {
                sourceLocationId = source,
                destinationLocationId = destination,
                lines = new[] { new { variantId, quantity } },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task DonateAsync(HttpClient client, Guid source, Guid variantId, int quantity)
    {
        using HttpResponseMessage response = await PostAsync(
            client,
            $"{InventoryRoute}/donations",
            new
            {
                movementType = "Donation",
                sourceLocationId = source,
                lines = new[] { new { variantId, quantity } },
            });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> PostSaleAsync(HttpClient client, Guid eventId, Guid variantId, int quantity) =>
        PostAsync(
            client,
            SalesRoute,
            new
            {
                saleDate = ToDate(),
                channel = "Event",
                eventId,
                paymentMethod = "Cash",
                lines = new[] { new { variantId, quantity, unitPrice = 10m, lineDiscount = 0m, tax = 0m } },
            });

    private static async Task SellAsync(HttpClient client, Guid eventId, Guid variantId, int quantity)
    {
        using HttpResponseMessage response = await PostSaleAsync(client, eventId, variantId, quantity);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<int> QuantityAsync(PenguinPlankDbContext context, Guid variantId, Guid locationId) =>
        await context.InventoryBalances
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();

    // Replays the ledger for one variant at one location: inflows minus outflows.
    private static async Task<int> LedgerBalanceAsync(PenguinPlankDbContext context, Guid variantId, Guid locationId)
    {
        var rows = await (
                from line in context.InventoryMovementLines
                join movement in context.InventoryMovements on line.InventoryMovementId equals movement.Id
                where line.VariantId == variantId
                    && (movement.SourceLocationId == locationId || movement.DestinationLocationId == locationId)
                select new { line.Quantity, Incoming = movement.DestinationLocationId == locationId })
            .ToListAsync();
        return rows.Sum(row => row.Incoming ? row.Quantity : -row.Quantity);
    }

    private async Task<(Guid EventId, Guid EventLocationId)> CreateEventAsync(HttpClient owner)
    {
        object body = new
        {
            name = $"Reconciliation market {Guid.NewGuid():N}",
            venue = "Pier 39",
            timezone = "America/Los_Angeles",
            start = $"{ToDate()}T09:00:00",
            end = $"{ToDate()}T17:00:00",
        };
        using HttpResponseMessage response = await PostAsync(owner, EventRoute, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Guid eventId = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();

        await using PenguinPlankDbContext context = _factory.CreateContext();
        Guid locationId = await context.Locations
            .Where(location => location.Type == LocationType.Event && location.EventId == eventId)
            .Select(location => location.Id)
            .SingleAsync();
        return (eventId, locationId);
    }

    private async Task<(Guid EventId, Guid EventLocationId)> CreateInProgressEventAsync(HttpClient owner)
    {
        (Guid eventId, Guid locationId) = await CreateEventAsync(owner);
        await using PenguinPlankDbContext context = _factory.CreateContext();
        await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Events] SET [Status] = 'InProgress' WHERE [Id] = {eventId}");
        return (eventId, locationId);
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

        // Receipts reach the workshop balance through the ledger in production. The seed writes the balance
        // directly, so the matching receipt movement keeps the ledger replay equal to the balance.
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

    private Task<HttpClient> NewStaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);
}
