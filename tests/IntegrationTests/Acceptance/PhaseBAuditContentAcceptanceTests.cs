using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
namespace IntegrationTests.Acceptance;
/// <summary>
/// Requirements 15.3 to 15.6 over the real HTTP pipeline and an isolated SQL Server database. Each Phase B mutation
/// type (Event, allocation, packing, stock movements, Sale, return, reversal, count, variance resolution, close,
/// packing template, production batch) is run by a known user and must add audit entries that name that user, carry a
/// timestamp inside the call window and the entity touched, and hold a summary with no value from the request: no card
/// digits, no contact details, and no secret. A browser mutation without a CSRF token is rejected by
/// <c>PhaseBRouteInventoryTests.PhaseBMutatingRoutes_WithoutCsrfToken_AreRejectedAsync</c> for every Phase B route; the
/// last test here adds that a rejected stock request and a rejected sale request change no balance, movement, sale, or
/// audit row.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class PhaseBAuditContentAcceptanceTests
{
    private const string Password = "Staff!Member#2025";
    private const string EventRoute = "/api/v1/events";
    private const string SalesRoute = "/api/v1/sales";
    private const string InventoryRoute = "/api/v1/inventory";
    private const string PackingItemRoute = "/api/v1/packing-items";
    private const string CardNumber = "4111111111111111";
    private const string ContactAddress = "12 Harbor Way, harbor.contact@example.test";
    private const string SecretText = "secret=hunter2-token";
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;
    private static readonly string[] s_sentinels = [CardNumber, ContactAddress, "harbor.contact", "hunter2", "Harbor Way"];

    // An audit summary is the operation, optionally followed by the NAMES of the changed properties.
    private static readonly Regex s_summaryShape = new(@"^(Created|Deleted|Updated(: [A-Za-z0-9]+(, [A-Za-z0-9]+)*)?)$", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex s_cardDigits = new(@"\d{13,19}", RegexOptions.None, TimeSpan.FromSeconds(1));
    private readonly AcceptanceApiFactory _factory;

    public PhaseBAuditContentAcceptanceTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PhaseBMutations_EachType_WriteAuditEntriesWithTheActorAndNoSensitiveContentAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string staffEmail = $"staff-{Guid.NewGuid():N}@penguinplank.test";
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, staffEmail, Password);
        Guid ownerId = await UserIdAsync(AcceptanceApiFactory.OwnerEmail);
        Guid staffId = await UserIdAsync(staffEmail);
        Assert.NotEqual(ownerId, staffId);
        var audited = new List<(string Mutation, AuditEntry Entry)>();

        // Event with sentinel contact, secret and card text in its free-text fields.
        Guid eventId = Guid.Empty;
        await AuditedAsync(
            "CreateEvent",
            ownerId,
            ["Event"],
            audited,
            async () =>
            {
                using HttpResponseMessage response = await PostAsync(
                    owner,
                    EventRoute,
                    new
                    {
                        name = $"Audit market {Guid.NewGuid():N}",
                        venue = $"Pier {CardNumber}",
                        address = ContactAddress,
                        notes = SecretText,
                        timezone = "America/Los_Angeles",
                        start = $"{ToDate()}T09:00:00",
                        end = $"{ToDate()}T17:00:00",
                    });
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                eventId = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
            });
        Guid eventLocation = await EventLocationAsync(eventId);
        await SetStatusAsync(eventId, "InProgress");
        Guid variantId = await SeedVariantAsync(workshopQuantity: 30);

        await AuditedAsync(
            "ReceiveStock",
            staffId,
            ["InventoryMovement"],
            audited,
            async () => AssertCreated(await PostAsync(
                staff,
                $"{InventoryRoute}/receipts",
                new { locationId = s_workshop, lines = new[] { new { variantId, quantity = 4 } } })));
        await AuditedAsync(
            "AdjustStock",
            ownerId,
            ["InventoryMovement"],
            audited,
            async () => AssertCreated(await PostAsync(
                owner,
                $"{InventoryRoute}/adjustments",
                new { locationId = s_workshop, variantId, signedQuantity = 1, reason = $"Recount {SecretText}" })));
        await AuditedAsync(
            "AllocateStock",
            ownerId,
            ["InventoryAllocation", "EventAllocation", "Allocation"],
            audited,
            async () => AssertCreated(await PostAsync(owner, $"{EventRoute}/{eventId}/allocations", new { variantId, quantity = 6 })));

        // Pack against the allocation, and check a consumable on the packing list.
        Guid productItem = Guid.NewGuid();
        Guid consumableItem = Guid.NewGuid();
        await AddPackingItemsAsync(eventId, productItem, consumableItem, variantId);
        await AuditedAsync(
            "PackItem",
            staffId,
            ["InventoryMovement", "EventPackingItem"],
            audited,
            async () => Assert.True((await PostAsync(staff, $"{PackingItemRoute}/{productItem}/pack", new { quantity = 4 })).IsSuccessStatusCode));
        string consumableTag = await ItemTagAsync(staff, eventId, consumableItem);
        await AuditedAsync(
            "CheckItem",
            staffId,
            ["EventPackingItem"],
            audited,
            async () => Assert.True((await PostAsync(
                staff,
                $"{PackingItemRoute}/{consumableItem}/check",
                new { isChecked = true, packedQuantity = 5 },
                ifMatch: consumableTag)).IsSuccessStatusCode));
        await AuditedAsync(
            "TransferStock",
            ownerId,
            ["InventoryMovement"],
            audited,
            async () => AssertCreated(await PostAsync(
                owner,
                $"{InventoryRoute}/transfers",
                new
                {
                    sourceLocationId = s_workshop,
                    destinationLocationId = eventLocation,
                    lines = new[] { new { variantId, quantity = 8 } },
                })));
        await AuditedAsync(
            "DonateStock",
            staffId,
            ["InventoryMovement"],
            audited,
            async () => Assert.True((await PostAsync(
                staff,
                $"{InventoryRoute}/donations",
                new { movementType = "Donation", sourceLocationId = eventLocation, lines = new[] { new { variantId, quantity = 1 } } })).IsSuccessStatusCode));

        Guid saleId = Guid.Empty;
        Guid saleLineId = Guid.Empty;
        await AuditedAsync(
            "RecordSale",
            staffId,
            ["Sale"],
            audited,
            async () =>
            {
                using HttpResponseMessage response = await PostAsync(staff, SalesRoute, SaleBody(eventId, variantId, 3, $"Ref {CardNumber}"));
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                JsonElement sale = await ReadJsonAsync(response);
                saleId = sale.GetProperty("saleId").GetGuid();
                saleLineId = sale.GetProperty("lines")[0].GetProperty("saleLineId").GetGuid();
            });
        await AuditedAsync(
            "RecordReturn",
            staffId,
            ["InventoryMovement"],
            audited,
            async () => AssertCreated(await PostAsync(
                staff,
                $"{SalesRoute}/{saleId}/returns",
                new { saleLineId, quantity = 1, refundAmount = 10m, disposition = "Restock", locationId = eventLocation })));
        Guid secondSaleId = Guid.Empty;
        using (HttpResponseMessage second = await PostAsync(staff, SalesRoute, SaleBody(eventId, variantId, 1, null)))
        {
            Assert.Equal(HttpStatusCode.Created, second.StatusCode);
            secondSaleId = (await ReadJsonAsync(second)).GetProperty("saleId").GetGuid();
        }

        await AuditedAsync(
            "ReverseSale",
            ownerId,
            ["InventoryMovement", "Sale", "SaleReversal"],
            audited,
            async () => Assert.True((await PostAsync(owner, $"{SalesRoute}/{secondSaleId}/reversal", new { reason = "Entered by mistake" })).IsSuccessStatusCode));

        // Four units reach the Event Location net of the sale, return, and donation: 8 - 3 + 1 - 1 + 1 (reversal) = 6.
        await AuditedAsync(
            "RecordCount",
            staffId,
            ["EventReconciliation", "EventReconciliationLine"],
            audited,
            async () => Assert.Equal(
                HttpStatusCode.OK,
                (await PostAsync(staff, $"{EventRoute}/{eventId}/reconciliation/count", new { variantId, countedQuantity = 5 })).StatusCode));
        await AuditedAsync(
            "ResolveVariance",
            ownerId,
            ["InventoryMovement", "EventReconciliationLine"],
            audited,
            async () => Assert.Equal(
                HttpStatusCode.OK,
                (await PostAsync(owner, $"{EventRoute}/{eventId}/reconciliation/resolve-variance", new { variantId, reason = $"Lost one {SecretText}" })).StatusCode));
        await AuditedAsync(
            "CloseEvent",
            ownerId,
            ["Event", "EventReconciliation"],
            audited,
            async () => Assert.Equal(HttpStatusCode.OK, (await PostAsync(owner, $"{EventRoute}/{eventId}/close", null)).StatusCode));
        await AuditedAsync(
            "CreatePackingTemplate",
            staffId,
            ["PackingTemplate"],
            audited,
            async () => AssertCreated(await PostAsync(
                staff,
                "/api/v1/packing-templates",
                new
                {
                    name = $"Audit kit {Guid.NewGuid():N}",
                    items = new object[] { new { kind = "Consumable", displayName = "Gift bags", plannedQuantity = 50 } },
                })));
        (Guid workflowId, Guid secondStageId) = await SeedWorkflowAsync();
        Guid batchId = Guid.Empty;
        await AuditedAsync(
            "CreateBatch",
            ownerId,
            ["ProductionBatch"],
            audited,
            async () =>
            {
                using HttpResponseMessage response = await PostAsync(
                    owner,
                    "/api/v1/production-batches",
                    new { workflowId, targetDate = new DateOnly(2031, 7, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), priority = 2, lines = new[] { new { variantId, quantity = 3 } } });
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                batchId = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
            });
        JsonElement batch = await GetJsonAsync(staff, $"/api/v1/production-batches/{batchId}");
        JsonElement line = batch.GetProperty("lines")[0];
        Guid batchLineId = line.GetProperty("lineId").GetGuid();
        await AuditedAsync(
            "AdvanceBatchLine",
            staffId,
            ["ProductionBatchLine", "StageHistory", "StageHistoryEntry"],
            audited,
            async () => Assert.Equal(
                HttpStatusCode.OK,
                (await PostAsync(
                    staff,
                    $"/api/v1/production-batches/{batchId}/lines/{batchLineId}/transition",
                    new { targetStageId = secondStageId },
                    ifMatch: line.GetProperty("eTag").GetString())).StatusCode));
        batch = await GetJsonAsync(owner, $"/api/v1/production-batches/{batchId}");
        await AuditedAsync(
            "CancelBatch",
            ownerId,
            ["ProductionBatch"],
            audited,
            async () => Assert.True(
                (await PostAsync(owner, $"/api/v1/production-batches/{batchId}/cancel", new { reason = $"Not needed {SecretText}" }, ifMatch: batch.GetProperty("eTag").GetString())).IsSuccessStatusCode));
        await AuditedAsync(
            "CreateWorkflow",
            ownerId,
            ["ProductionWorkflow"],
            audited,
            async () => AssertCreated(await PostAsync(
                owner,
                "/api/v1/production-workflows",
                new { name = $"Audit flow {Guid.NewGuid():N}", stages = new object[] { new { name = "Glue-up" }, new { name = "Sand" } } })));
        Guid statusEvent = await CreateEventAsync(owner);
        string statusTag = await EventTagAsync(owner, statusEvent);
        await AuditedAsync(
            "ChangeEventStatus",
            ownerId,
            ["Event"],
            audited,
            async () => Assert.True((await PostAsync(owner, $"{EventRoute}/{statusEvent}/status", new { status = "Applied" }, ifMatch: statusTag)).IsSuccessStatusCode));
        // Every entry written by the flow holds the operation and property names only.
        Assert.All(audited, item =>
        {
            string summary = item.Entry.PermittedChangeSummary;
            Assert.True(s_summaryShape.IsMatch(summary), $"{item.Mutation}: unexpected audit summary '{summary}'.");
            Assert.False(s_cardDigits.IsMatch(summary), $"{item.Mutation}: the summary holds card digits.");
            Assert.DoesNotContain('@', summary);
            Assert.All(s_sentinels, sentinel => Assert.DoesNotContain(sentinel, summary, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain("hunter2", item.Entry.Action, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task PhaseBStockAndSaleRoutes_WithoutCsrfToken_AreRejectedAndChangeNothingAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(workshopQuantity: 10);
        Guid destination = await CreateLocationAsync();
        int movementsBefore = await CountAsync(context => context.InventoryMovements.CountAsync());
        int salesBefore = await CountAsync(context => context.Sales.CountAsync());
        int auditBefore = await CountAsync(context => context.AuditEntries.CountAsync());

        using HttpResponseMessage transfer = await PostAsync(
            owner,
            $"{InventoryRoute}/transfers",
            new { sourceLocationId = s_workshop, destinationLocationId = destination, lines = new[] { new { variantId, quantity = 3 } } },
            csrf: false);
        using HttpResponseMessage sale = await PostAsync(
            owner,
            SalesRoute,
            new
            {
                saleDate = ToDate(),
                channel = "Market",
                locationId = s_workshop,
                paymentMethod = "Cash",
                lines = new[] { new { variantId, quantity = 2, unitPrice = 10m, lineDiscount = 0m, tax = 0m } },
            },
            csrf: false);

        foreach (HttpResponseMessage response in new[] { transfer, sale })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("CSRF", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(10, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(0, await QuantityAsync(verify, variantId, destination));
        Assert.Equal(movementsBefore, await CountAsync(context => context.InventoryMovements.CountAsync()));
        Assert.Equal(salesBefore, await CountAsync(context => context.Sales.CountAsync()));
        Assert.Equal(auditBefore, await CountAsync(context => context.AuditEntries.CountAsync()));
    }

    private static string ToDate() => new DateOnly(2031, 6, 7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static object SaleBody(Guid eventId, Guid variantId, int quantity, string? externalReference) =>
        new
        {
            saleDate = ToDate(),
            channel = "Event",
            eventId,
            externalReference,
            paymentMethod = "Cash",
            lines = new[] { new { variantId, quantity, unitPrice = 10m, lineDiscount = 0m, tax = 0m } },
        };

    private static void AssertCreated(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.Created, $"Expected 201, got {(int)response.StatusCode}.");
        }
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string route, object? body, bool csrf = true, string? ifMatch = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, route);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (csrf)
        {
            request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        }

        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        using HttpResponseMessage response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static async Task<Guid> CreateEventAsync(HttpClient owner)
    {
        using HttpResponseMessage response = await PostAsync(
            owner,
            EventRoute,
            new
            {
                name = $"Audit status market {Guid.NewGuid():N}",
                venue = "Pier 39",
                timezone = "America/Los_Angeles",
                start = $"{ToDate()}T09:00:00",
                end = $"{ToDate()}T17:00:00",
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<string> EventTagAsync(HttpClient client, Guid eventId)
    {
        using HttpResponseMessage response = await client.GetAsync($"{EventRoute}/{eventId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }
    private static async Task<string> ItemTagAsync(HttpClient client, Guid eventId, Guid itemId)
    {
        using HttpResponseMessage response = await client.GetAsync($"{EventRoute}/{eventId}/packing-items");
        JsonElement root = await ReadJsonAsync(response);
        foreach (string list in new[] { "products", "consumables", "equipment" })
        {
            foreach (JsonElement item in root.GetProperty(list).EnumerateArray())
            {
                if (item.GetProperty("itemId").GetGuid() == itemId)
                {
                    return item.GetProperty("eTag").GetString()!;
                }
            }
        }

        throw new InvalidOperationException("The packing item is not on the packing plan.");
    }

    private async Task AuditedAsync(
        string mutation,
        Guid expectedActor,
        string[] expectedEntityTypes,
        List<(string Mutation, AuditEntry Entry)> collected,
        Func<Task> run)
    {
        HashSet<Guid> before;
        await using (PenguinPlankDbContext context = _factory.CreateContext())
        {
            before = [.. await context.AuditEntries.AsNoTracking().Select(entry => entry.Id).ToListAsync()];
        }

        DateTimeOffset started = DateTimeOffset.UtcNow.AddMinutes(-1);
        await run();
        DateTimeOffset finished = DateTimeOffset.UtcNow.AddMinutes(1);
        List<AuditEntry> added;
        await using (PenguinPlankDbContext context = _factory.CreateContext())
        {
            added = [.. (await context.AuditEntries.AsNoTracking().ToListAsync()).Where(entry => !before.Contains(entry.Id))];
        }

        Assert.NotEmpty(added);
        Assert.All(added, entry =>
        {
            Assert.Equal(expectedActor, entry.ActorId);
            Assert.InRange(entry.Timestamp, started, finished);
            Assert.NotEqual(Guid.Empty, entry.EntityId);
            Assert.False(string.IsNullOrWhiteSpace(entry.Action));
        });
        Assert.True(
            added.Any(entry => expectedEntityTypes.Contains(entry.EntityType, StringComparer.Ordinal)),
            $"{mutation}: expected an audit entry for one of [{string.Join(", ", expectedEntityTypes)}], found [{string.Join(", ", added.Select(entry => entry.EntityType).Distinct())}].");
        collected.AddRange(added.Select(entry => (mutation, entry)));
    }

    private async Task<Guid> UserIdAsync(string email)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        return await context.Users.Where(user => user.Email == email).Select(user => user.Id).SingleAsync();
    }

    private async Task<int> CountAsync(Func<PenguinPlankDbContext, Task<int>> count)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        return await count(context);
    }

    private static async Task<int> QuantityAsync(PenguinPlankDbContext context, Guid variantId, Guid locationId) =>
        await context.InventoryBalances
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();

    private async Task<Guid> EventLocationAsync(Guid eventId)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        return await context.Locations
            .Where(location => location.Type == LocationType.Event && location.EventId == eventId)
            .Select(location => location.Id)
            .SingleAsync();
    }

    private async Task SetStatusAsync(Guid eventId, string status)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Events] SET [Status] = {status} WHERE [Id] = {eventId}");
    }

    private async Task<Guid> CreateLocationAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var location = new Location
        {
            Id = Guid.NewGuid(),
            Name = $"Shelf {Guid.NewGuid():N}",
            LocationCode = $"LOC-{Guid.NewGuid():N}",
            Type = LocationType.Workshop,
        };
        context.Locations.Add(location);
        await context.SaveChangesAsync();
        return location.Id;
    }

    private async Task AddPackingItemsAsync(Guid eventId, Guid productItemId, Guid consumableItemId, Guid variantId)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        context.EventPackingItems.AddRange(
            new EventPackingItem
            {
                Id = productItemId,
                EventId = eventId,
                ReferenceType = PackingItemKindNames.ToStored(PackingItemKind.Product),
                ReferenceId = variantId,
                PlannedQuantity = 6,
            },
            new EventPackingItem
            {
                Id = consumableItemId,
                EventId = eventId,
                ReferenceType = PackingItemKindNames.ToStored(PackingItemKind.Consumable),
                DisplayName = "Gift bags",
                PlannedQuantity = 20,
            });
        await context.SaveChangesAsync();
    }

    private async Task<(Guid WorkflowId, Guid SecondStageId)> SeedWorkflowAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        context.ProductionWorkflows.Add(workflow);
        var second = new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 1 };
        context.WorkflowStages.AddRange(
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            second);
        await context.SaveChangesAsync();
        return (workflow.Id, second.Id);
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

        // The seed writes the balance directly, so a matching receipt movement keeps the ledger equal to it.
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
}
