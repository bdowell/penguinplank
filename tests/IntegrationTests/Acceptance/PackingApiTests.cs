using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of the packing endpoints over the real HTTP pipeline and an isolated SQL Server database:
/// template creation with product, Consumable and Equipment items, idempotent retry, reference validation, the
/// copy of template items into an Event's packing lines, independence from later template edits, the distinct item
/// kinds of the packing list, and that packing setup never touches an <c>InventoryBalance</c> (requirements 6.8,
/// 6.9, 6.10).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class PackingApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string TemplateRoute = "/api/v1/packing-templates";
    private const string EventRoute = "/api/v1/events";

    private readonly AcceptanceApiFactory _factory;

    public PackingApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostTemplate_StaffWithAllThreeKinds_CreatesTemplateAndReadsItBackAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();

        using HttpResponseMessage created = await SendAsync(staff, HttpMethod.Post, TemplateRoute, TemplateBody(seed), idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Guid templateId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();
        Assert.Equal($"{TemplateRoute}/{templateId}", created.Headers.Location!.OriginalString);
        using HttpResponseMessage read = await staff.GetAsync($"{TemplateRoute}/{templateId}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        JsonElement json = await ReadJsonAsync(read);
        Assert.StartsWith("Market kit-", json.GetProperty("name").GetString(), StringComparison.Ordinal);
        Assert.True(json.GetProperty("isActive").GetBoolean());
        Assert.Equal(3, json.GetProperty("itemCount").GetInt32());
        JsonElement[] items = [.. json.GetProperty("items").EnumerateArray()];
        Assert.Equal(["Product", "Consumable", "Equipment"], items.Select(item => item.GetProperty("kind").GetString()));
        Assert.Equal(seed.VariantId, items[0].GetProperty("referenceId").GetGuid());
        Assert.Equal(4, items[0].GetProperty("plannedQuantity").GetInt32());
        Assert.Equal("wrap in tissue", items[0].GetProperty("instructions").GetString());
        Assert.Equal("Gift bags", items[1].GetProperty("label").GetString());
        Assert.True(!items[1].TryGetProperty("referenceId", out JsonElement consumableReference) || consumableReference.ValueKind == JsonValueKind.Null);
        Assert.Equal(50, items[1].GetProperty("plannedQuantity").GetInt32());
        Assert.Equal(seed.EquipmentId, items[2].GetProperty("referenceId").GetGuid());
        Assert.Equal("Canopy", items[2].GetProperty("label").GetString());
    }

    [Fact]
    public async Task PostTemplate_ByOwner_IsAllowedAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, TemplateRoute, TemplateBody(seed), idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task PostTemplate_RetryWithSameKey_ReturnsSameIdAndStoresOneTemplateAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        string key = Guid.NewGuid().ToString();
        object body = TemplateBody(seed, name: $"Retry-{Guid.NewGuid():N}");

        using HttpResponseMessage first = await SendAsync(staff, HttpMethod.Post, TemplateRoute, body, idempotencyKey: key);
        using HttpResponseMessage retry = await SendAsync(staff, HttpMethod.Post, TemplateRoute, body, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Guid id = (await ReadJsonAsync(first)).GetProperty("id").GetGuid();
        Assert.Equal(id, (await ReadJsonAsync(retry)).GetProperty("id").GetGuid());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(1, await verify.PackingTemplates.CountAsync(template => template.Id == id));
        Assert.Equal(3, await verify.PackingTemplateItems.CountAsync(item => item.PackingTemplateId == id));
    }

    [Fact]
    public async Task PostTemplate_SameKeyChangedBody_ReturnsConflictAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        string key = Guid.NewGuid().ToString();
        using HttpResponseMessage first = await SendAsync(staff, HttpMethod.Post, TemplateRoute, TemplateBody(seed, name: "A"), idempotencyKey: key);

        using HttpResponseMessage conflict = await SendAsync(staff, HttpMethod.Post, TemplateRoute, TemplateBody(seed, name: "B"), idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task PostTemplate_MissingIdempotencyKeyOrCsrfToken_ReturnsBadRequestAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        using HttpRequestMessage noCsrf = new(HttpMethod.Post, TemplateRoute) { Content = JsonContent.Create(TemplateBody(seed)) };
        noCsrf.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        using HttpResponseMessage noKey = await SendAsync(staff, HttpMethod.Post, TemplateRoute, TemplateBody(seed), idempotencyKey: null);
        using HttpResponseMessage noToken = await staff.SendAsync(noCsrf);

        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
    }

    [Fact]
    public async Task PostTemplate_Unauthenticated_ReturnsUnauthorizedAsync()
    {
        using HttpClient anonymous = _factory.CreateClient();

        using HttpResponseMessage response = await anonymous.PostAsJsonAsync(TemplateRoute, new { });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("zero-quantity")]
    [InlineData("unknown-kind")]
    [InlineData("consumable-without-name")]
    [InlineData("product-without-reference")]
    [InlineData("unknown-variant")]
    [InlineData("unknown-equipment")]
    [InlineData("event-assigned-equipment")]
    [InlineData("no-items")]
    public async Task PostTemplate_InvalidBody_ReturnsBadRequestAndStoresNothingAsync(string scenario)
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        string name = $"Invalid-{Guid.NewGuid():N}";
        object[] items = scenario switch
        {
            "zero-quantity" => [new { kind = "Product", referenceId = seed.VariantId, plannedQuantity = 0 }],
            "unknown-kind" => [new { kind = "Gadget", referenceId = seed.VariantId, plannedQuantity = 1 }],
            "consumable-without-name" => [new { kind = "Consumable", plannedQuantity = 1 }],
            "product-without-reference" => [new { kind = "Product", plannedQuantity = 1 }],
            "unknown-variant" => [new { kind = "Product", referenceId = Guid.NewGuid(), plannedQuantity = 1 }],
            "unknown-equipment" => [new { kind = "Equipment", referenceId = Guid.NewGuid(), plannedQuantity = 1 }],
            "event-assigned-equipment" => [new { kind = "Equipment", referenceId = seed.AssignedEquipmentId, plannedQuantity = 1 }],
            _ => [],
        };

        using HttpResponseMessage response = await SendAsync(
            staff, HttpMethod.Post, TemplateRoute, new { name, items }, idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.PackingTemplates.AnyAsync(template => template.Name == name));
    }

    [Fact]
    public async Task PostTemplate_ArchivedVariantOrEquipment_ReturnsConflictAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();

        using HttpResponseMessage variant = await SendAsync(
            staff,
            HttpMethod.Post,
            TemplateRoute,
            new { name = "Archived variant", items = new object[] { new { kind = "Product", referenceId = seed.ArchivedVariantId, plannedQuantity = 1 } } },
            idempotencyKey: Guid.NewGuid().ToString());
        using HttpResponseMessage equipment = await SendAsync(
            staff,
            HttpMethod.Post,
            TemplateRoute,
            new { name = "Archived equipment", items = new object[] { new { kind = "Equipment", referenceId = seed.ArchivedEquipmentId, plannedQuantity = 1 } } },
            idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Conflict, variant.StatusCode);
        Assert.Contains("ArchivedRecord", await variant.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, equipment.StatusCode);
    }

    [Fact]
    public async Task GetTemplates_ListsWithItemCountTotalAndPagingAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        string token = Guid.NewGuid().ToString("N");
        await CreateTemplateAsync(staff, TemplateBody(seed, name: $"List-{token}-A"));
        await CreateTemplateAsync(staff, TemplateBody(seed, name: $"List-{token}-B"));

        JsonElement all = await GetJsonAsync(staff, $"{TemplateRoute}?pageSize=200");
        JsonElement oversized = await GetJsonAsync(staff, $"{TemplateRoute}?pageSize=5000");
        JsonElement pageOne = await GetJsonAsync(staff, $"{TemplateRoute}?pageSize=1");

        JsonElement[] mine = [.. all.GetProperty("items").EnumerateArray().Where(item => item.GetProperty("name").GetString()!.StartsWith($"List-{token}", StringComparison.Ordinal))];
        Assert.Equal([$"List-{token}-A", $"List-{token}-B"], mine.Select(item => item.GetProperty("name").GetString()));
        Assert.All(mine, item => Assert.Equal(3, item.GetProperty("itemCount").GetInt32()));
        Assert.All(mine, item => Assert.Empty(item.GetProperty("items").EnumerateArray()));
        Assert.True(all.GetProperty("totalCount").GetInt64() >= 2);
        Assert.Equal(200, oversized.GetProperty("pageSize").GetInt32());
        Assert.Single(pageOne.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task GetTemplate_UnknownId_ReturnsNotFoundAsync()
    {
        using HttpClient staff = await NewStaffAsync();

        using HttpResponseMessage response = await staff.GetAsync($"{TemplateRoute}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PostPackingPlan_FromTemplate_CopiesEveryItemAsDistinctKindsWithoutTouchingStockAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        Guid templateId = await CreateTemplateAsync(staff, TemplateBody(seed));
        Guid eventId = await CreateEventAsync();
        long balancesBefore = await CountBalancesAsync();

        using HttpResponseMessage response = await SendAsync(
            staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId }, idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"{EventRoute}/{eventId}/packing-items", response.Headers.Location!.OriginalString);
        JsonElement created = await ReadJsonAsync(response);
        Assert.Equal(3, created.GetProperty("itemCount").GetInt32());
        JsonElement list = await GetJsonAsync(staff, $"{EventRoute}/{eventId}/packing-items");
        Assert.Equal(eventId, list.GetProperty("eventId").GetGuid());
        JsonElement product = Assert.Single(list.GetProperty("products").EnumerateArray());
        JsonElement consumable = Assert.Single(list.GetProperty("consumables").EnumerateArray());
        JsonElement equipment = Assert.Single(list.GetProperty("equipment").EnumerateArray());
        Assert.Equal("Product", product.GetProperty("kind").GetString());
        Assert.Equal(seed.VariantId, product.GetProperty("referenceId").GetGuid());
        Assert.Equal("Walnut tray", product.GetProperty("label").GetString());
        Assert.Equal(4, product.GetProperty("plannedQuantity").GetInt32());
        Assert.Equal(0, product.GetProperty("actualQuantity").GetInt32());
        Assert.False(product.GetProperty("isChecked").GetBoolean());
        Assert.Equal("wrap in tissue", product.GetProperty("instructions").GetString());
        Assert.False(string.IsNullOrEmpty(product.GetProperty("eTag").GetString()));
        Assert.Equal("Consumable", consumable.GetProperty("kind").GetString());
        Assert.Equal("Gift bags", consumable.GetProperty("label").GetString());
        Assert.Equal(50, consumable.GetProperty("plannedQuantity").GetInt32());
        Assert.Equal("Equipment", equipment.GetProperty("kind").GetString());
        Assert.Equal(seed.EquipmentId, equipment.GetProperty("referenceId").GetGuid());
        Assert.Equal("Canopy", equipment.GetProperty("label").GetString());
        Assert.Equal(balancesBefore, await CountBalancesAsync());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.All(
            await verify.EventPackingItems.Where(item => item.EventId == eventId).ToListAsync(),
            item => Assert.Null(item.AllocationId));
    }

    [Fact]
    public async Task PostPackingPlan_TemplateEditedAfterCopy_LeavesPackingLinesUnchangedAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        Guid templateId = await CreateTemplateAsync(staff, TemplateBody(seed));
        Guid eventId = await CreateEventAsync();
        using HttpResponseMessage copied = await SendAsync(
            staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId }, idempotencyKey: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, copied.StatusCode);
        string before = (await GetJsonAsync(staff, $"{EventRoute}/{eventId}/packing-items")).GetRawText();

        await using (PenguinPlankDbContext edit = _factory.CreateContext())
        {
            PackingTemplate template = await edit.PackingTemplates.SingleAsync(candidate => candidate.Id == templateId);
            template.Name = "Renamed after copy";
            template.ActiveFlag = false;
            List<PackingTemplateItem> items = await edit.PackingTemplateItems.Where(item => item.PackingTemplateId == templateId).ToListAsync();
            foreach (PackingTemplateItem item in items)
            {
                item.PlannedQuantity = 999;
                item.Instructions = "changed after copy";
                item.DisplayName = item.DisplayName is null ? null : "Changed name";
            }

            edit.PackingTemplateItems.Remove(items[0]);
            await edit.SaveChangesAsync();
        }

        string after = (await GetJsonAsync(staff, $"{EventRoute}/{eventId}/packing-items")).GetRawText();
        Assert.Equal(before, after);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        List<EventPackingItem> lines = await verify.EventPackingItems.Where(item => item.EventId == eventId).ToListAsync();
        Assert.Equal(3, lines.Count);
        Assert.DoesNotContain(lines, line => line.PlannedQuantity == 999 || line.Instructions == "changed after copy" || line.DisplayName == "Changed name");
        Assert.Equal(
            "Gift bags",
            Assert.Single(lines, line => line.ReferenceType == "Consumable").DisplayName);
    }

    [Fact]
    public async Task PostPackingPlan_TemplateEditedAfterCopy_NewTemplateStillCopiesTheEditedValuesAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        Guid templateId = await CreateTemplateAsync(staff, TemplateBody(seed));
        await using (PenguinPlankDbContext edit = _factory.CreateContext())
        {
            foreach (PackingTemplateItem item in await edit.PackingTemplateItems.Where(item => item.PackingTemplateId == templateId).ToListAsync())
            {
                item.PlannedQuantity = 7;
            }

            await edit.SaveChangesAsync();
        }

        Guid eventId = await CreateEventAsync();
        using HttpResponseMessage response = await SendAsync(
            staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId }, idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.All(await verify.EventPackingItems.Where(item => item.EventId == eventId).ToListAsync(), item => Assert.Equal(7, item.PlannedQuantity));
    }

    [Fact]
    public async Task PostPackingPlan_RetryWithSameKey_ReturnsSameCountAndCreatesOneSetOfLinesAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        Guid templateId = await CreateTemplateAsync(staff, TemplateBody(seed));
        Guid eventId = await CreateEventAsync();
        string key = Guid.NewGuid().ToString();

        using HttpResponseMessage first = await SendAsync(staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId }, idempotencyKey: key);
        using HttpResponseMessage retry = await SendAsync(staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId }, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal(3, (await ReadJsonAsync(retry)).GetProperty("itemCount").GetInt32());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(3, await verify.EventPackingItems.CountAsync(item => item.EventId == eventId));
    }

    [Fact]
    public async Task PostPackingPlan_SecondPlanUnderNewKey_ReturnsConflictAndKeepsTheFirstPlanAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        Guid templateId = await CreateTemplateAsync(staff, TemplateBody(seed));
        Guid eventId = await CreateEventAsync();
        using HttpResponseMessage first = await SendAsync(staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId }, idempotencyKey: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using HttpResponseMessage second = await SendAsync(staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId }, idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(3, await verify.EventPackingItems.CountAsync(item => item.EventId == eventId));
    }

    [Fact]
    public async Task PostPackingPlan_ConcurrentRequestsForOneEvent_CreateExactlyOnePlanAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        Guid templateId = await CreateTemplateAsync(staff, TemplateBody(seed));
        Guid eventId = await CreateEventAsync();

        Task<HttpResponseMessage>[] attempts =
        [
            .. Enumerable.Range(0, 4).Select(_ => SendAsync(
                staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId }, idempotencyKey: Guid.NewGuid().ToString())),
        ];
        HttpResponseMessage[] responses = await Task.WhenAll(attempts);

        try
        {
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            Assert.Equal(3, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
            await using PenguinPlankDbContext verify = _factory.CreateContext();
            Assert.Equal(3, await verify.EventPackingItems.CountAsync(item => item.EventId == eventId));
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
    public async Task PostPackingPlan_UnknownEventOrTemplate_ReturnsNotFoundAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        Guid templateId = await CreateTemplateAsync(staff, TemplateBody(seed));
        Guid eventId = await CreateEventAsync();

        using HttpResponseMessage noEvent = await SendAsync(staff, HttpMethod.Post, $"{EventRoute}/{Guid.NewGuid()}/packing-plan", new { templateId }, idempotencyKey: Guid.NewGuid().ToString());
        using HttpResponseMessage noTemplate = await SendAsync(staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId = Guid.NewGuid() }, idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.NotFound, noEvent.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, noTemplate.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.EventPackingItems.AnyAsync(item => item.EventId == eventId));
    }

    [Fact]
    public async Task PostPackingPlan_MissingTemplateIdOrKey_ReturnsBadRequestAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid eventId = await CreateEventAsync();

        using HttpResponseMessage noTemplate = await SendAsync(staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { }, idempotencyKey: Guid.NewGuid().ToString());
        using HttpResponseMessage noKey = await SendAsync(staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId = Guid.NewGuid() }, idempotencyKey: null);

        Assert.Equal(HttpStatusCode.BadRequest, noTemplate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
    }

    [Theory]
    [InlineData("Closed", HttpStatusCode.Conflict, "EventClosed")]
    [InlineData("Canceled", HttpStatusCode.Conflict, "IllegalStateTransition")]
    public async Task PostPackingPlan_ClosedOrCanceledEvent_ReturnsConflictAndCreatesNothingAsync(
        string status,
        HttpStatusCode expected,
        string errorCode)
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        Guid templateId = await CreateTemplateAsync(staff, TemplateBody(seed));
        Guid eventId = await CreateEventAsync();
        await using (PenguinPlankDbContext edit = _factory.CreateContext())
        {
            (await edit.Events.SingleAsync(candidate => candidate.Id == eventId)).Status = status;
            await edit.SaveChangesAsync();
        }

        using HttpResponseMessage response = await SendAsync(staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId }, idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(expected, response.StatusCode);
        Assert.Contains(errorCode, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.EventPackingItems.AnyAsync(item => item.EventId == eventId));
    }

    [Fact]
    public async Task PostPackingPlan_InactiveTemplate_ReturnsConflictAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        Guid templateId = await CreateTemplateAsync(staff, TemplateBody(seed));
        Guid eventId = await CreateEventAsync();
        await using (PenguinPlankDbContext edit = _factory.CreateContext())
        {
            (await edit.PackingTemplates.SingleAsync(candidate => candidate.Id == templateId)).ActiveFlag = false;
            await edit.SaveChangesAsync();
        }

        using HttpResponseMessage response = await SendAsync(staff, HttpMethod.Post, $"{EventRoute}/{eventId}/packing-plan", new { templateId }, idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("ArchivedRecord", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetPackingItems_EventWithoutPlan_ReturnsEmptyKindListsAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid eventId = await CreateEventAsync();

        JsonElement list = await GetJsonAsync(staff, $"{EventRoute}/{eventId}/packing-items");

        Assert.Empty(list.GetProperty("products").EnumerateArray());
        Assert.Empty(list.GetProperty("consumables").EnumerateArray());
        Assert.Empty(list.GetProperty("equipment").EnumerateArray());
    }

    [Fact]
    public async Task GetPackingItems_UnknownEventOrAnonymous_ReturnsNotFoundOrUnauthorizedAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        using HttpClient anonymous = _factory.CreateClient();

        using HttpResponseMessage unknown = await staff.GetAsync($"{EventRoute}/{Guid.NewGuid()}/packing-items");
        using HttpResponseMessage unauthenticated = await anonymous.GetAsync($"{EventRoute}/{Guid.NewGuid()}/packing-items");

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
    }

    [Fact]
    public async Task PackingTemplateItems_ZeroPlannedQuantity_IsRejectedByTheDatabaseAsync()
    {
        Seed seed = await SeedAsync();
        using HttpClient staff = await NewStaffAsync();
        Guid templateId = await CreateTemplateAsync(staff, TemplateBody(seed));
        await using PenguinPlankDbContext context = _factory.CreateContext();
        context.PackingTemplateItems.Add(new PackingTemplateItem
        {
            Id = Guid.NewGuid(),
            PackingTemplateId = templateId,
            ReferenceType = "Consumable",
            DisplayName = "Zero",
            PlannedQuantity = 0,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    private static object TemplateBody(Seed seed, string? name = null) =>
        new
        {
            name = name ?? $"Market kit-{Guid.NewGuid():N}",
            description = "Everything for a Saturday market",
            items = new object[]
            {
                new { kind = "Product", referenceId = seed.VariantId, plannedQuantity = 4, instructions = "wrap in tissue" },
                new { kind = "Consumable", displayName = "Gift bags", plannedQuantity = 50 },
                new { kind = "Equipment", referenceId = seed.EquipmentId, plannedQuantity = 1 },
            },
        };

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        object body,
        string? idempotencyKey = null)
    {
        using HttpRequestMessage request = new(method, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        using HttpResponseMessage response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static async Task<Guid> CreateTemplateAsync(HttpClient client, object body)
    {
        using HttpResponseMessage response = await SendAsync(client, HttpMethod.Post, TemplateRoute, body, idempotencyKey: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateEventAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string date = new DateOnly(2031, 6, 7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        object body = new
        {
            name = $"Packing market {Guid.NewGuid():N}",
            venue = "Pier 39",
            timezone = "America/Los_Angeles",
            start = $"{date}T09:00:00",
            end = $"{date}T17:00:00",
        };
        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, EventRoute, body, idempotencyKey: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<long> CountBalancesAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        return await context.InventoryBalances.LongCountAsync();
    }

    private async Task<Seed> SeedAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = "Board",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };
        ProductVariant NewVariant(string name, bool active) => new()
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"SKU-{Guid.NewGuid():N}",
            Name = name,
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = active,
        };

        ProductVariant variant = NewVariant("Walnut tray", active: true);
        ProductVariant archived = NewVariant("Old tray", active: false);
        EventEquipment canopy = new() { Id = Guid.NewGuid(), Name = "Canopy", ActiveFlag = true };
        EventEquipment retired = new() { Id = Guid.NewGuid(), Name = "Retired table", ActiveFlag = false };
        EventEquipment assigned = new() { Id = Guid.NewGuid(), Name = "Assigned table", ActiveFlag = true, EventId = Guid.NewGuid() };
        context.Products.Add(product);
        context.ProductVariants.AddRange(variant, archived);
        context.EventEquipment.AddRange(canopy, retired, assigned);
        await context.SaveChangesAsync();
        return new Seed(variant.Id, archived.Id, canopy.Id, retired.Id, assigned.Id);
    }

    private Task<HttpClient> NewStaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);

    private sealed record Seed(Guid VariantId, Guid ArchivedVariantId, Guid EquipmentId, Guid ArchivedEquipmentId, Guid AssignedEquipmentId);
}
