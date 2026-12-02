using System.Net;
using System.Text.Json;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of <c>GET /api/v1/events/{id}/packing-list</c> over the real HTTP pipeline and an isolated SQL Server
/// database: grouping by kind with planned, allocated and packed quantities and checklist state, shortage, missing
/// Equipment and unfinished-product flags, Staff safety, and the unknown-Event 404 (requirements 14.1, 14.2, 14.7).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class PackingListApiTests
{
    private const string Password = "Staff!Member#2025";
    private static readonly string[] s_ownerOnlyNameParts = ["fee", "cost", "margin", "profit"];

    private readonly AcceptanceApiFactory _factory;

    public PackingListApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PackingList_AsStaff_GroupsAndFlagsLinesWithoutFeeOrCostFieldsAsync()
    {
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            Password);
        Seeded seeded = await SeedAsync();

        using HttpResponseMessage response = await staff.GetAsync($"/api/v1/events/{seeded.EventId}/packing-list");
        JsonElement body = ParseJson(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Packing list market", body.GetProperty("eventName").GetString());

        // Shortage = planned - packed - eligible stock = 10 - 3 - 5 (see the seed).
        JsonElement shortProduct = FindByGuid(body.GetProperty("products"), seeded.ShortItemId);
        Assert.Equal("Packing list walnut tray", shortProduct.GetProperty("label").GetString());
        Assert.Equal(
            (10, 4, 3, 2, true, false),
            (
                shortProduct.GetProperty("plannedQuantity").GetInt32(),
                shortProduct.GetProperty("allocatedQuantity").GetInt32(),
                shortProduct.GetProperty("packedQuantity").GetInt32(),
                shortProduct.GetProperty("shortageQuantity").GetInt32(),
                shortProduct.GetProperty("isUnfinishedProduct").GetBoolean(),
                shortProduct.GetProperty("isChecked").GetBoolean()));

        JsonElement finished = FindByGuid(body.GetProperty("products"), seeded.FinishedItemId);
        Assert.Equal((0, false), (finished.GetProperty("shortageQuantity").GetInt32(), finished.GetProperty("isUnfinishedProduct").GetBoolean()));

        Assert.True(FindByGuid(body.GetProperty("equipment"), seeded.MissingEquipmentItemId).GetProperty("isMissingEquipment").GetBoolean());
        JsonElement checkedEquipment = FindByGuid(body.GetProperty("equipment"), seeded.CheckedEquipmentItemId);
        Assert.Equal((false, true), (checkedEquipment.GetProperty("isMissingEquipment").GetBoolean(), checkedEquipment.GetProperty("isChecked").GetBoolean()));
        JsonElement bags = FindByGuid(body.GetProperty("consumables"), seeded.ConsumableItemId);
        Assert.Equal(("Packing list bags", 20), (bags.GetProperty("label").GetString(), bags.GetProperty("plannedQuantity").GetInt32()));

        Assert.Equal(
            (1, 1, 1),
            (
                body.GetProperty("shortageCount").GetInt32(),
                body.GetProperty("missingEquipmentCount").GetInt32(),
                body.GetProperty("unfinishedProductCount").GetInt32()));
        Assert.Empty(OwnerOnlyPropertyNames(body));
    }

    [Fact]
    public async Task PackingList_AsOwner_ReturnsTheSameListAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Seeded seeded = await SeedAsync();

        using HttpResponseMessage response = await owner.GetAsync($"/api/v1/events/{seeded.EventId}/packing-list");
        JsonElement body = ParseJson(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        FindByGuid(body.GetProperty("products"), seeded.ShortItemId);
        Assert.Empty(OwnerOnlyPropertyNames(body));
    }

    [Fact]
    public async Task PackingList_UnknownEvent_IsNotFoundAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await owner.GetAsync($"/api/v1/events/{Guid.NewGuid()}/packing-list");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PackingList_WithoutASession_IsUnauthorizedAsync()
    {
        using HttpClient anonymous = _factory.CreateApiClient();

        using HttpResponseMessage response = await anonymous.GetAsync($"/api/v1/events/{Guid.NewGuid()}/packing-list");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static JsonElement ParseJson(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static JsonElement FindByGuid(JsonElement array, Guid id)
    {
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.GetProperty("itemId").GetGuid() == id)
            {
                return item;
            }
        }

        Assert.Fail($"No line with itemId {id} was returned.");
        return default;
    }

    private static List<string> OwnerOnlyPropertyNames(JsonElement element)
    {
        List<string> found = [];
        Collect(element, found);
        return found;

        static void Collect(JsonElement node, List<string> found)
        {
            switch (node.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (JsonProperty property in node.EnumerateObject())
                    {
                        if (s_ownerOnlyNameParts.Any(part => property.Name.Contains(part, StringComparison.OrdinalIgnoreCase)))
                        {
                            found.Add(property.Name);
                        }

                        Collect(property.Value, found);
                    }

                    break;
                case JsonValueKind.Array:
                    foreach (JsonElement item in node.EnumerateArray())
                    {
                        Collect(item, found);
                    }

                    break;
            }
        }
    }

    private async Task<Seeded> SeedAsync()
    {
        DateTimeOffset start = DateTimeOffset.UtcNow.AddDays(10);
        await using PenguinPlankDbContext context = _factory.CreateContext();

        var packingEvent = new Event
        {
            Id = Guid.NewGuid(),
            Name = "Packing list market",
            Venue = "Pier 39",
            Timezone = "America/Los_Angeles",
            StartDate = start,
            EndDate = start.AddHours(8),
            Status = "Planned",
            ApplicationFee = 25m,
            BoothFee = 150m,
        };
        context.Events.Add(packingEvent);

        var product = new Product { Id = Guid.NewGuid(), Name = "Packing list board", PublicationState = PublicationState.Draft, ActiveFlag = true };
        ProductVariant shortVariant = NewVariant(product.Id, "Packing list walnut tray");
        ProductVariant finishedVariant = NewVariant(product.Id, "Packing list birch board");
        context.Products.Add(product);
        context.ProductVariants.AddRange(shortVariant, finishedVariant);

        // Workshop holds 5 of the short variant and the Event reserves 4 undelivered, so 1 is unreserved and the
        // eligible stock is 4 + 1 = 5. The shortage is 10 planned - 3 packed - 5 eligible = 2.
        context.InventoryBalances.AddRange(
            new InventoryBalance { Id = Guid.NewGuid(), VariantId = shortVariant.Id, LocationId = PhaseBReferenceData.WorkshopLocationId, Quantity = 5 },
            new InventoryBalance { Id = Guid.NewGuid(), VariantId = finishedVariant.Id, LocationId = PhaseBReferenceData.WorkshopLocationId, Quantity = 0 });
        context.InventoryAllocations.Add(new InventoryAllocation
        {
            Id = Guid.NewGuid(),
            EventId = packingEvent.Id,
            VariantId = shortVariant.Id,
            AllocatedQuantity = 4,
            FulfilledQuantity = 0,
            State = AllocationState.Reserved,
        });

        var tent = new EventEquipment { Id = Guid.NewGuid(), Name = "Packing list tent", ActiveFlag = true };
        var table = new EventEquipment { Id = Guid.NewGuid(), Name = "Packing list table", ActiveFlag = true };
        context.EventEquipment.AddRange(tent, table);

        EventPackingItem shortItem = NewItem(packingEvent.Id, PackingItemKind.Product, shortVariant.Id, planned: 10, packed: 3, isChecked: false, displayName: null);
        EventPackingItem finishedItem = NewItem(packingEvent.Id, PackingItemKind.Product, finishedVariant.Id, planned: 2, packed: 2, isChecked: true, displayName: null);
        EventPackingItem missingTent = NewItem(packingEvent.Id, PackingItemKind.Equipment, tent.Id, planned: 1, packed: 0, isChecked: false, displayName: null);
        EventPackingItem checkedTable = NewItem(packingEvent.Id, PackingItemKind.Equipment, table.Id, planned: 1, packed: 1, isChecked: true, displayName: null);
        EventPackingItem bags = NewItem(packingEvent.Id, PackingItemKind.Consumable, null, planned: 20, packed: 0, isChecked: false, displayName: "Packing list bags");
        context.EventPackingItems.AddRange(shortItem, finishedItem, missingTent, checkedTable, bags);

        await context.SaveChangesAsync();
        return new Seeded(packingEvent.Id, shortItem.Id, finishedItem.Id, missingTent.Id, checkedTable.Id, bags.Id);
    }

    private static ProductVariant NewVariant(Guid productId, string name) =>
        new()
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            Sku = $"SKU-{Guid.NewGuid():N}",
            Name = name,
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };

    private static EventPackingItem NewItem(
        Guid eventId,
        PackingItemKind kind,
        Guid? referenceId,
        int planned,
        int packed,
        bool isChecked,
        string? displayName) =>
        new()
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            ReferenceType = PackingItemKindNames.ToStored(kind),
            ReferenceId = referenceId,
            DisplayName = displayName,
            PlannedQuantity = planned,
            ActualQuantity = packed,
            IsChecked = isChecked,
        };

    private sealed record Seeded(
        Guid EventId,
        Guid ShortItemId,
        Guid FinishedItemId,
        Guid MissingEquipmentItemId,
        Guid CheckedEquipmentItemId,
        Guid ConsumableItemId);
}
