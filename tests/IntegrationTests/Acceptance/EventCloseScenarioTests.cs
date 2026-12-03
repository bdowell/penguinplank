using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CsCheck;
using IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
namespace IntegrationTests.Acceptance;
/// <summary>
/// Master scenario 7 and Property 52 on the real HTTP pipeline and an isolated SQL Server database (requirements
/// 12.13, 18.7): pack (transfer to the Event Location), sell, donate, return, count and close an Event, with a
/// discrepancy that needs a documented Owner resolution before the Event closes. The property variant runs the same
/// sequence for random quantities and checks that the stored reconciliation line, the balance, and a replay of the
/// ledger agree, and that the balance of the variant still equals its ledger replay after the close. The database is shared by the collection and other tests seed balances without ledger rows, so the replay is checked for this test's variant only.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class EventCloseScenarioTests
{
    private const string Password = "Staff!Member#2025";
    private const string EventRoute = "/api/v1/events";
    private const string SalesRoute = "/api/v1/sales";
    private const string InventoryRoute = "/api/v1/inventory";
    private const int PropertyIterations = 20;
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;
    private readonly AcceptanceApiFactory _factory;

    public EventCloseScenarioTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task EventClose_PackSellDonateReturnCountWithDiscrepancy_ClosesOnlyAfterADocumentedOwnerResolutionAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            Password);
        (Guid eventId, Guid eventLocation) = await CreateInProgressEventAsync(owner);
        Guid variantId = await SeedVariantAsync(10);

        // Pack 10, sell 4, donate 1, take 1 of the sold items back: 10 - 4 - 1 + 1 = 6 expected; the count is 5.
        await TransferAsync(owner, variantId, s_workshop, eventLocation, 10);
        (Guid saleId, Guid saleLineId) = await SellAsync(staff, eventId, variantId, 4);
        await DonateAsync(staff, eventLocation, variantId, 1);
        using HttpResponseMessage returned = await PostAsync(
            staff,
            $"{SalesRoute}/{saleId}/returns",
            new { saleLineId, quantity = 1, refundAmount = 10m, disposition = "Restock", locationId = eventLocation });
        Assert.Equal(HttpStatusCode.Created, returned.StatusCode);
        using HttpResponseMessage count = await PostAsync(
            staff,
            $"{EventRoute}/{eventId}/reconciliation/count",
            new { variantId, countedQuantity = 5 });
        JsonElement line = Assert.Single((await ReadJsonAsync(count)).GetProperty("lines").EnumerateArray());
        Assert.Equal(6, line.GetProperty("expectedEndingQuantity").GetInt32());
        Assert.Equal(1, line.GetProperty("restockedReturns").GetInt32());
        Assert.Equal(-1, line.GetProperty("variance").GetInt32());

        // The discrepancy blocks the close: Staff are forbidden, the Owner is refused until a resolution exists.
        using HttpResponseMessage staffClose = await PostAsync(staff, $"{EventRoute}/{eventId}/close", null);
        using HttpResponseMessage ownerCloseUnresolved = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null);
        Assert.Equal(HttpStatusCode.Forbidden, staffClose.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, ownerCloseUnresolved.StatusCode);
        Assert.Contains("VarianceUnresolved", await ownerCloseUnresolved.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using (PenguinPlankDbContext open = _factory.CreateContext())
        {
            Assert.Equal("InProgress", await StatusAsync(open, eventId));
        }

        using HttpResponseMessage resolve = await PostAsync(
            owner,
            $"{EventRoute}/{eventId}/reconciliation/resolve-variance",
            new { variantId, reason = "One tray was lost at the market" });
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
        using HttpResponseMessage close = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null);
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);

        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal("Closed", await StatusAsync(verify, eventId));
        EventReconciliationLine stored = await StoredLineAsync(verify, eventId);
        Assert.Equal(
            (0, 10, 1, -4, -1, -1, 5, 5, -1),
            (
                stored.OpeningQuantity,
                stored.TransfersInQuantity,
                stored.RestockedReturnsQuantity,
                stored.SalesQuantity,
                stored.DonationsQuantity,
                stored.CorrectionsQuantity,
                stored.ExpectedEndingQuantity,
                stored.CountedQuantity,
                stored.Variance));
        Assert.Equal("One tray was lost at the market", stored.VarianceResolutionReason);
        Assert.Equal(5, await BalanceAsync(verify, variantId, eventLocation));
        Assert.Equal(5, await LedgerReplayAsync(verify, variantId, eventLocation));
        Assert.DoesNotContain(await LedgerReconciliation.FindMismatchesAsync(_factory.ConnectionString, CancellationToken.None), mismatch => mismatch.VariantId == variantId);
    }

    [Fact]
    public async Task EventClose_AnyPackSellDonateReturnCountSequence_ReconcilesTheClosedEventToTheLedgerAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            Password);
        await Gen.Select(Gen.Int[1, 12], Gen.Int[0, 12], Gen.Int[0, 12], Gen.Int[0, 12], Gen.Int[-2, 2]).SampleAsync(
            async sample =>
            {
                (int packedDraw, int soldDraw, int donatedDraw, int returnedDraw, int countOffset) = sample;
                int packed = packedDraw;
                int sold = soldDraw % (packed + 1);
                int donated = donatedDraw % (packed - sold + 1);
                int returned = returnedDraw % (sold + 1);
                int expected = packed - sold - donated + returned;
                int counted = Math.Max(0, expected + countOffset);
                int variance = counted - expected;
                (Guid eventId, Guid eventLocation) = await CreateInProgressEventAsync(owner);
                Guid variantId = await SeedVariantAsync(packed);
                await TransferAsync(owner, variantId, s_workshop, eventLocation, packed);
                if (sold > 0)
                {
                    (Guid saleId, Guid saleLineId) = await SellAsync(staff, eventId, variantId, sold);
                    if (returned > 0)
                    {
                        using HttpResponseMessage returnResponse = await PostAsync(
                            staff,
                            $"{SalesRoute}/{saleId}/returns",
                            new { saleLineId, quantity = returned, refundAmount = 10m, disposition = "Restock", locationId = eventLocation });
                        Assert.Equal(HttpStatusCode.Created, returnResponse.StatusCode);
                    }
                }

                if (donated > 0)
                {
                    await DonateAsync(staff, eventLocation, variantId, donated);
                }

                using HttpResponseMessage count = await PostAsync(
                    owner,
                    $"{EventRoute}/{eventId}/reconciliation/count",
                    new { variantId, countedQuantity = counted });
                Assert.Equal(HttpStatusCode.OK, count.StatusCode);
                if (variance != 0)
                {
                    using HttpResponseMessage resolve = await PostAsync(
                        owner,
                        $"{EventRoute}/{eventId}/reconciliation/resolve-variance",
                        new { variantId, reason = "Counted at the end of the market" });
                    Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
                }

                using HttpResponseMessage close = await PostAsync(owner, $"{EventRoute}/{eventId}/close", null);
                Assert.Equal(HttpStatusCode.OK, close.StatusCode);
                await using PenguinPlankDbContext verify = _factory.CreateContext();
                Assert.Equal("Closed", await StatusAsync(verify, eventId));
                EventReconciliationLine stored = await StoredLineAsync(verify, eventId);
                Assert.Equal(
                    (packed, -sold, -donated, returned, variance, counted, counted),
                    (
                        stored.TransfersInQuantity,
                        stored.SalesQuantity,
                        stored.DonationsQuantity,
                        stored.RestockedReturnsQuantity,
                        stored.CorrectionsQuantity,
                        stored.ExpectedEndingQuantity,
                        stored.CountedQuantity));
                Assert.Equal(variance, stored.Variance);
                Assert.Equal(counted, await BalanceAsync(verify, variantId, eventLocation));
                Assert.Equal(counted, await LedgerReplayAsync(verify, variantId, eventLocation));
                Assert.DoesNotContain(await LedgerReconciliation.FindMismatchesAsync(_factory.ConnectionString, CancellationToken.None), mismatch => mismatch.VariantId == variantId);
            },
            iter: PropertyIterations);
    }

    private static string ToDate() => new DateOnly(2031, 6, 7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string route, object? body)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, route);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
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

    private static async Task<(Guid SaleId, Guid SaleLineId)> SellAsync(HttpClient client, Guid eventId, Guid variantId, int quantity)
    {
        using HttpResponseMessage response = await PostAsync(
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
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        JsonElement sale = await ReadJsonAsync(response);
        return (sale.GetProperty("saleId").GetGuid(), sale.GetProperty("lines")[0].GetProperty("saleLineId").GetGuid());
    }

    private static Task<string?> StatusAsync(PenguinPlankDbContext context, Guid eventId) =>
        context.Events.Where(candidate => candidate.Id == eventId).Select(candidate => (string?)candidate.Status).SingleAsync();

    private static async Task<EventReconciliationLine> StoredLineAsync(PenguinPlankDbContext context, Guid eventId)
    {
        EventReconciliation reconciliation = await context.EventReconciliations.SingleAsync(candidate => candidate.EventId == eventId);
        return await context.EventReconciliationLines.SingleAsync(candidate => candidate.EventReconciliationId == reconciliation.Id);
    }

    private static async Task<int> BalanceAsync(PenguinPlankDbContext context, Guid variantId, Guid locationId) =>
        await context.InventoryBalances
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();

    // Replays the ledger for one variant at one location: inflows minus outflows.
    private static async Task<int> LedgerReplayAsync(PenguinPlankDbContext context, Guid variantId, Guid locationId)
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

    private async Task<(Guid EventId, Guid EventLocationId)> CreateInProgressEventAsync(HttpClient owner)
    {
        object body = new
        {
            name = $"Close scenario market {Guid.NewGuid():N}",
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

        // The seed writes the workshop balance directly, so a matching receipt movement keeps the ledger replay
        // equal to the balance.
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
