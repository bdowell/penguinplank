using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Master scenario 3 and the cancellation property on a real SQL Server database over the HTTP pipeline. The remaining
/// market scenarios already have their own tests: allocating to two Events and refusing the conflicting allocation
/// (<c>AllocationApiTests.PostAllocation_ExceedingStockAcrossEvents_...</c>), many concurrent allocations never
/// exceeding stock (<c>AllocationApiTests.PostAllocation_ConcurrentRequestsForOneVariant_...</c>), pack with a retry
/// under the same key (<c>EventStockApiTests.PostPack_RetryWithTheSameKey_...</c>) and a stale-ETag Event edit
/// returning 412 (<c>EventApiTests.PatchEvent_StaleETag_...</c>). This class adds the exact two-command race, and the
/// cancel of an Event that holds both a fulfilled and an unfulfilled allocation (requirements 7.1, 7.6, 8.9, 8.10, 18.3).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class MarketScenarioTests
{
    private const string EventRoute = "/api/v1/events";
    private const string ItemRoute = "/api/v1/packing-items";
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;
    private readonly AcceptanceApiFactory _factory;

    public MarketScenarioTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostAllocation_TwoConcurrentCommandsForTheSameStock_AcceptExactlyOneAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(workshopQuantity: 5);
        Guid first = await CreateEventAsync(owner);
        Guid second = await CreateEventAsync(owner);

        HttpResponseMessage[] responses = await Task.WhenAll(
            AllocateAsync(owner, first, variantId, 3),
            AllocateAsync(owner, second, variantId, 3));

        try
        {
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            HttpResponseMessage refused = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Contains("AllocationExceedsAvailability", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            await using PenguinPlankDbContext verify = _factory.CreateContext();
            InventoryAllocation reserved = await verify.InventoryAllocations.SingleAsync(allocation => allocation.VariantId == variantId);
            Assert.Equal(AllocationState.Reserved, reserved.State);
            Assert.Equal(3, reserved.AllocatedQuantity);
            Assert.Equal(5, await QuantityAsync(verify, variantId, s_workshop));
            Assert.False(await verify.InventoryMovementLines.AnyAsync(line => line.VariantId == variantId));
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
    public async Task PostCancel_FulfilledAndUnfulfilledAllocations_ReleasesOnlyTheUnfulfilledAndLeavesTheEventLocationAloneAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid packedVariant = await SeedVariantAsync(workshopQuantity: 10);
        Guid unpackedVariant = await SeedVariantAsync(workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, packedVariant, planned: 2);
        using (HttpResponseMessage fulfilledAllocation = await AllocateAsync(owner, eventId, packedVariant, 2))
        {
            Assert.Equal(HttpStatusCode.Created, fulfilledAllocation.StatusCode);
        }

        using (HttpResponseMessage unfulfilledAllocation = await AllocateAsync(owner, eventId, unpackedVariant, 3))
        {
            Assert.Equal(HttpStatusCode.Created, unfulfilledAllocation.StatusCode);
        }

        using (HttpResponseMessage packed = await SendAsync(
            owner, HttpMethod.Post, $"{ItemRoute}/{itemId}/pack", new { quantity = 2 }, key: Guid.NewGuid().ToString()))
        {
            Assert.Equal(HttpStatusCode.OK, packed.StatusCode);
        }

        int movementsBefore;
        Guid eventLocation;
        await using (PenguinPlankDbContext before = _factory.CreateContext())
        {
            eventLocation = await before.Locations
                .Where(location => location.Type == LocationType.Event && location.EventId == eventId)
                .Select(location => location.Id)
                .SingleAsync();
            movementsBefore = await before.InventoryMovements.CountAsync(movement => movement.DestinationLocationId == eventLocation);
            Assert.Equal(AllocationState.Fulfilled, (await before.InventoryAllocations.SingleAsync(a => a.VariantId == packedVariant)).State);
            Assert.Equal(AllocationState.Reserved, (await before.InventoryAllocations.SingleAsync(a => a.VariantId == unpackedVariant)).State);
        }

        using HttpResponseMessage cancel = await SendAsync(
            owner, HttpMethod.Post, $"{EventRoute}/{eventId}/cancel", key: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        JsonElement body = await ReadJsonAsync(cancel);
        Assert.False(body.GetProperty("isCanceled").GetBoolean());
        JsonElement toReturn = Assert.Single(body.GetProperty("stockToReturn").EnumerateArray());
        Assert.Equal(packedVariant, toReturn.GetProperty("variantId").GetGuid());
        Assert.Equal(2, toReturn.GetProperty("quantity").GetInt32());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(AllocationState.Fulfilled, (await verify.InventoryAllocations.SingleAsync(a => a.VariantId == packedVariant)).State);
        Assert.Equal(AllocationState.Released, (await verify.InventoryAllocations.SingleAsync(a => a.VariantId == unpackedVariant)).State);
        Assert.Equal(2, await QuantityAsync(verify, packedVariant, eventLocation));
        Assert.Equal(8, await QuantityAsync(verify, packedVariant, s_workshop));
        Assert.Equal(10, await QuantityAsync(verify, unpackedVariant, s_workshop));
        Assert.Equal(movementsBefore, await verify.InventoryMovements.CountAsync(movement => movement.DestinationLocationId == eventLocation));
        Assert.NotEqual("Canceled", (await verify.Events.SingleAsync(candidate => candidate.Id == eventId)).Status);
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        object? body = null,
        string? key = null)
    {
        using HttpRequestMessage request = new(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> AllocateAsync(HttpClient owner, Guid eventId, Guid variantId, int quantity) =>
        SendAsync(
            owner,
            HttpMethod.Post,
            $"{EventRoute}/{eventId}/allocations",
            new { variantId, quantity },
            key: Guid.NewGuid().ToString());

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private static async Task<Guid> CreateEventAsync(HttpClient owner)
    {
        string date = new DateOnly(2031, 6, 7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        object body = new
        {
            name = $"Scenario market {Guid.NewGuid():N}",
            venue = "Pier 39",
            timezone = "America/Los_Angeles",
            start = $"{date}T09:00:00",
            end = $"{date}T17:00:00",
        };
        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, EventRoute, body, key: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<int> QuantityAsync(PenguinPlankDbContext context, Guid variantId, Guid locationId) =>
        await context.InventoryBalances
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();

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
        return variant.Id;
    }

    private async Task<Guid> SeedProductLineAsync(Guid eventId, Guid variantId, int planned)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var item = new EventPackingItem
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            ReferenceType = PackingItemKindNames.ToStored(PackingItemKind.Product),
            ReferenceId = variantId,
            PlannedQuantity = planned,
            ActualQuantity = 0,
        };
        context.EventPackingItems.Add(item);
        await context.SaveChangesAsync();
        return item.Id;
    }
}
