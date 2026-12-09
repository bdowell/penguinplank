using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of <c>GET /api/v1/dashboard</c> over the real HTTP pipeline and an isolated SQL Server database:
/// upcoming Events by start time, overdue and due-before-next-event batches, blocked stages with next actions, packing
/// shortages, missing Equipment and unpacked Consumables, resolving links, Staff safety, and rate limiting
/// (requirements 13.1 to 13.5, 13.9, 13.10, 15.2, 15.10).
/// </summary>
/// <remarks>
/// The database is shared by the whole collection, so each test finds its own rows by id. Its Events start within hours
/// and its batches carry the year 2000, so they stay inside the bounded panels ahead of rows other tests seed.
/// </remarks>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class DashboardApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string Route = "/api/v1/dashboard";
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);
    private static readonly string[] s_ownerOnlyNameParts = ["fee", "cost", "margin", "profit"];

    private readonly AcceptanceApiFactory _factory;

    public DashboardApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Dashboard_AsStaff_ShowsEveryPhaseBPanelWithLinksAndNoOwnerOnlyFieldsAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seeded seeded = await SeedAsync();

        using HttpResponseMessage response = await staff.GetAsync(Route);
        JsonElement body = ParseJson(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Next events: only upcoming, in start order; the past and canceled Events are absent.
        string[] eventIds = [.. body.GetProperty("nextEvents").EnumerateArray().Select(item => item.GetProperty("eventId").GetString()!)];
        Assert.Equal(
            [seeded.SoonEventId.ToString(), seeded.LaterEventId.ToString()],
            eventIds.Where(id => id == seeded.SoonEventId.ToString() || id == seeded.LaterEventId.ToString()));
        Assert.DoesNotContain(seeded.PastEventId.ToString(), eventIds);
        Assert.DoesNotContain(seeded.CanceledEventId.ToString(), eventIds);
        JsonElement soon = FindByGuid(body.GetProperty("nextEvents"), "eventId", seeded.SoonEventId);
        Assert.Equal($"/api/v1/events/{seeded.SoonEventId}", soon.GetProperty("link").GetString());

        // Production deadlines: marks and links; a completed batch is absent.
        JsonElement overdue = FindByGuid(body.GetProperty("productionDeadlines"), "batchId", seeded.OverdueBatchId);
        Assert.True(overdue.GetProperty("isOverdue").GetBoolean());
        Assert.True(overdue.GetProperty("isDueBeforeNextEvent").GetBoolean());
        Assert.Equal(6, overdue.GetProperty("remainingQuantity").GetInt32());
        Assert.Equal($"/api/v1/production-batches/{seeded.OverdueBatchId}", overdue.GetProperty("link").GetString());
        JsonElement today = FindByGuid(body.GetProperty("productionDeadlines"), "batchId", seeded.TodayBatchId);
        Assert.False(today.GetProperty("isOverdue").GetBoolean());
        Assert.True(today.GetProperty("isDueBeforeNextEvent").GetBoolean());
        Assert.DoesNotContain(
            body.GetProperty("productionDeadlines").EnumerateArray(),
            item => item.GetProperty("batchId").GetGuid() == seeded.CompletedBatchId);

        // Blocked stages: remaining quantity and the next action.
        JsonElement blocked = FindByGuid(body.GetProperty("blockedStages"), "lineId", seeded.BlockedLineId);
        Assert.Equal("Cure", blocked.GetProperty("stageName").GetString());
        Assert.Equal(8, blocked.GetProperty("remainingQuantity").GetInt32());
        Assert.Equal("Sand", blocked.GetProperty("nextStageName").GetString());
        Assert.Equal("Advance to Sand when the wait ends.", blocked.GetProperty("nextAction").GetString());
        Assert.Equal($"/api/v1/production-batches/{seeded.OverdueBatchId}", blocked.GetProperty("link").GetString());

        // Shortage = planned - packed - eligible available stock (10 - 3 - 2 = 5); a covered line is absent.
        JsonElement shortage = FindByGuid(body.GetProperty("shortages"), "packingItemId", seeded.ShortProductItemId);
        Assert.Equal((10, 3, 5), (shortage.GetProperty("plannedQuantity").GetInt32(), shortage.GetProperty("packedQuantity").GetInt32(), shortage.GetProperty("shortageQuantity").GetInt32()));
        Assert.Equal("Dashboard walnut tray", shortage.GetProperty("label").GetString());
        Assert.Equal($"/api/v1/events/{seeded.SoonEventId}/packing-items", shortage.GetProperty("link").GetString());
        Assert.DoesNotContain(
            body.GetProperty("shortages").EnumerateArray(),
            item => item.GetProperty("packingItemId").GetGuid() == seeded.CoveredProductItemId);

        // Unchecked Equipment and Consumables only.
        JsonElement equipment = FindByGuid(body.GetProperty("missingEquipment"), "packingItemId", seeded.MissingEquipmentItemId);
        Assert.Equal("Dashboard tent", equipment.GetProperty("label").GetString());
        Assert.DoesNotContain(
            body.GetProperty("missingEquipment").EnumerateArray(),
            item => item.GetProperty("packingItemId").GetGuid() == seeded.CheckedEquipmentItemId);
        JsonElement consumable = FindByGuid(body.GetProperty("unpackedConsumables"), "packingItemId", seeded.UnpackedConsumableItemId);
        Assert.Equal("Dashboard bags", consumable.GetProperty("label").GetString());
        Assert.DoesNotContain(
            body.GetProperty("unpackedConsumables").EnumerateArray(),
            item => item.GetProperty("packingItemId").GetGuid() == seeded.PackedConsumableItemId);

        // No listing, wholesale, contribution, or costing panel, and no Owner-only field name anywhere.
        Assert.Equal(
            ["blockedStages", "businessTimeZone", "businessToday", "generatedAtUtc", "missingEquipment", "nextEvents", "productionDeadlines", "shortages", "unpackedConsumables"],
            body.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Empty(OwnerOnlyPropertyNames(body));
    }

    [Fact]
    public async Task Dashboard_MarketUnderway_IsStillListedWithItsHoursAndTheBusinessDateAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Event running = NewEvent("Dashboard running market", DateTimeOffset.UtcNow.AddHours(-2), "InProgress");
        running.Address = "1 Market St";
        await using (PenguinPlankDbContext context = _factory.CreateContext())
        {
            context.Events.Add(running);
            await context.SaveChangesAsync();
        }

        using HttpResponseMessage response = await staff.GetAsync(Route);
        JsonElement body = ParseJson(await response.Content.ReadAsStringAsync());

        JsonElement listed = FindByGuid(body.GetProperty("nextEvents"), "eventId", running.Id);
        Assert.Equal(running.EndDate, listed.GetProperty("endInstant").GetDateTimeOffset());
        Assert.Equal("1 Market St", listed.GetProperty("address").GetString());
        Assert.Equal("America/Los_Angeles", body.GetProperty("businessTimeZone").GetString());
        DateOnly expectedToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles")).DateTime);
        Assert.Equal(expectedToday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), body.GetProperty("businessToday").GetString());

        // The database is shared, so the running market is closed again for the other tests.
        await using PenguinPlankDbContext cleanup = _factory.CreateContext();
        await cleanup.Events.Where(item => item.Id == running.Id).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, "Closed"));
    }

    [Fact]
    public async Task Dashboard_AsOwner_ReturnsTheSameShapeAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Seeded seeded = await SeedAsync();

        using HttpResponseMessage response = await owner.GetAsync(Route);
        JsonElement body = ParseJson(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        FindByGuid(body.GetProperty("nextEvents"), "eventId", seeded.SoonEventId);
        FindByGuid(body.GetProperty("shortages"), "packingItemId", seeded.ShortProductItemId);
        Assert.Empty(OwnerOnlyPropertyNames(body));
    }

    [Fact]
    public async Task Dashboard_WithoutASession_IsUnauthorizedAsync()
    {
        using HttpClient anonymous = _factory.CreateApiClient();

        using HttpResponseMessage response = await anonymous.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void Dashboard_Route_IsRateLimited()
    {
        RouteEndpoint endpoint = Assert.Single(_factory.Services
                .GetRequiredService<EndpointDataSource>()
                .Endpoints
                .OfType<RouteEndpoint>()
, candidate => candidate.RoutePattern.RawText == Route);

        Assert.Equal("costly", endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);
    }

    private static JsonElement ParseJson(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static JsonElement FindByGuid(JsonElement array, string property, Guid id)
    {
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.GetProperty(property).GetGuid() == id)
            {
                return item;
            }
        }

        Assert.Fail($"No item with {property} {id} was returned.");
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

    private Task<HttpClient> NewStaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);

    private async Task<Seeded> SeedAsync()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using PenguinPlankDbContext context = _factory.CreateContext();

        Event soon = NewEvent("Dashboard soon market", now.AddMinutes(30), "Planned");
        Event later = NewEvent("Dashboard later market", now.AddMinutes(45), null);
        Event past = NewEvent("Dashboard past market", now.AddDays(-3), "InProgress");
        Event canceled = NewEvent("Dashboard canceled market", now.AddMinutes(35), "Canceled");
        context.Events.AddRange(soon, later, past, canceled);

        // Packing: 10 planned, 3 packed, 2 available in the workshop and none reserved -> shortage of 5.
        var product = new Product { Id = Guid.NewGuid(), Name = "Dashboard board", PublicationState = PublicationState.Draft, ActiveFlag = true };
        ProductVariant shortVariant = NewVariant(product.Id, "Dashboard walnut tray");
        ProductVariant coveredVariant = NewVariant(product.Id, "Dashboard covered tray");
        context.Products.Add(product);
        context.ProductVariants.AddRange(shortVariant, coveredVariant);
        context.InventoryBalances.AddRange(
            new InventoryBalance { Id = Guid.NewGuid(), VariantId = shortVariant.Id, LocationId = PhaseBReferenceData.WorkshopLocationId, Quantity = 2 },
            new InventoryBalance { Id = Guid.NewGuid(), VariantId = coveredVariant.Id, LocationId = PhaseBReferenceData.WorkshopLocationId, Quantity = 20 });
        var tent = new EventEquipment { Id = Guid.NewGuid(), Name = "Dashboard tent", ActiveFlag = true };
        var table = new EventEquipment { Id = Guid.NewGuid(), Name = "Dashboard table", ActiveFlag = true };
        context.EventEquipment.AddRange(tent, table);

        EventPackingItem shortItem = NewPackingItem(soon.Id, PackingItemKind.Product, shortVariant.Id, planned: 10, packed: 3, isChecked: false, displayName: null);
        EventPackingItem coveredItem = NewPackingItem(soon.Id, PackingItemKind.Product, coveredVariant.Id, planned: 10, packed: 3, isChecked: false, displayName: null);
        EventPackingItem missingEquipment = NewPackingItem(soon.Id, PackingItemKind.Equipment, tent.Id, planned: 1, packed: 0, isChecked: false, displayName: null);
        EventPackingItem checkedEquipment = NewPackingItem(soon.Id, PackingItemKind.Equipment, table.Id, planned: 1, packed: 1, isChecked: true, displayName: null);
        EventPackingItem unpackedConsumable = NewPackingItem(soon.Id, PackingItemKind.Consumable, null, planned: 20, packed: 0, isChecked: false, displayName: "Dashboard bags");
        EventPackingItem packedConsumable = NewPackingItem(soon.Id, PackingItemKind.Consumable, null, planned: 5, packed: 5, isChecked: true, displayName: "Dashboard tape");
        context.EventPackingItems.AddRange(shortItem, coveredItem, missingEquipment, checkedEquipment, unpackedConsumable, packedConsumable);

        // Production: one overdue batch (also due before the next Event) that holds a blocked line, one due today, one completed.
        DateOnly localToday = LocalDateConverter.GetToday(TimeProvider.System, s_zone);
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Dashboard-{Guid.NewGuid():N}", ActiveFlag = true };
        WorkflowStage[] stages =
        [
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Cure", SequenceOrder = 1 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 2 },
        ];
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(stages);
        ProductionBatch overdue = NewBatch(workflow.Id, "Dashboard-open", new DateOnly(2000, 1, 1), planned: 10, completed: 4);
        ProductionBatch dueToday = NewBatch(workflow.Id, "Dashboard-open", localToday, planned: 3, completed: 0);
        ProductionBatch completed = NewBatch(workflow.Id, BatchCompletionPolicy.CompletedBatchStatus, new DateOnly(2000, 1, 2), planned: 3, completed: 3);
        context.ProductionBatches.AddRange(overdue, dueToday, completed);
        var blockedLine = new ProductionBatchLine
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = overdue.Id,
            VariantId = shortVariant.Id,
            PlannedQuantity = 8,
            CurrentStageId = stages[1].Id,
            Disposition = BatchCreationPolicy.InitialLineDisposition,
            WaitUntilUtc = now.AddHours(2),
        };
        var freeLine = new ProductionBatchLine
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = dueToday.Id,
            VariantId = shortVariant.Id,
            PlannedQuantity = 3,
            CurrentStageId = stages[0].Id,
            Disposition = BatchCreationPolicy.InitialLineDisposition,
        };
        context.ProductionBatchLines.AddRange(blockedLine, freeLine);

        await context.SaveChangesAsync();
        return new Seeded(
            soon.Id,
            later.Id,
            past.Id,
            canceled.Id,
            overdue.Id,
            dueToday.Id,
            completed.Id,
            blockedLine.Id,
            shortItem.Id,
            coveredItem.Id,
            missingEquipment.Id,
            checkedEquipment.Id,
            unpackedConsumable.Id,
            packedConsumable.Id);
    }

    private static Event NewEvent(string name, DateTimeOffset start, string? status) =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Venue = "Pier 39",
            Timezone = "America/Los_Angeles",
            StartDate = start,
            EndDate = start.AddHours(8),
            Status = status,
            ApplicationFee = 25m,
            BoothFee = 150m,
        };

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

    private static EventPackingItem NewPackingItem(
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

    private static ProductionBatch NewBatch(Guid workflowId, string status, DateOnly target, int planned, int completed) =>
        new()
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflowId,
            VariantId = Guid.NewGuid(),
            PlannedQuantity = planned,
            CompletedQuantity = completed,
            Priority = 1,
            Status = status,
            TargetDate = LocalDateConverter.ToStoredValue(target, s_zone),
        };

    private sealed record Seeded(
        Guid SoonEventId,
        Guid LaterEventId,
        Guid PastEventId,
        Guid CanceledEventId,
        Guid OverdueBatchId,
        Guid TodayBatchId,
        Guid CompletedBatchId,
        Guid BlockedLineId,
        Guid ShortProductItemId,
        Guid CoveredProductItemId,
        Guid MissingEquipmentItemId,
        Guid CheckedEquipmentItemId,
        Guid UnpackedConsumableItemId,
        Guid PackedConsumableItemId);
}
