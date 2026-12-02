using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of the allocation endpoints over the real HTTP pipeline and an isolated SQL Server database:
/// reservation without any stock movement, the Available_Stock limit across Events, release, stale <c>If-Match</c>,
/// idempotent retry, piece rules, true concurrent allocations that never exceed stock, the planned, allocated, packed
/// and shortage figures, and the Owner-only commands (requirements 7.1 to 7.10).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class AllocationApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string EventRoute = "/api/v1/events";
    private const string AllocationRoute = "/api/v1/allocations";
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;

    private readonly AcceptanceApiFactory _factory;

    public AllocationApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostAllocation_WithinStock_ReservesWithoutAnyLedgerEntryOrBalanceChangeAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);

        using HttpResponseMessage response = await AllocateAsync(owner, eventId, variantId, 4);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Guid allocationId = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
        JsonElement allocation = Assert.Single((await GetAllocationsAsync(owner, eventId)).GetProperty("allocations").EnumerateArray());
        Assert.Equal(allocationId, allocation.GetProperty("allocationId").GetGuid());
        Assert.Equal("Reserved", allocation.GetProperty("state").GetString());
        Assert.Equal(4, allocation.GetProperty("allocatedQuantity").GetInt32());
        Assert.Equal(0, allocation.GetProperty("fulfilledQuantity").GetInt32());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(10, await WorkshopQuantityAsync(verify, variantId));
        Assert.Equal(0, await verify.InventoryMovementLines.CountAsync(line => line.VariantId == variantId));
    }

    [Fact]
    public async Task PostAllocation_ExceedingStockAcrossEvents_ReturnsConflictNamingTheShortageAndChangesNothingAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 5);
        Guid first = await CreateEventAsync(owner);
        Guid second = await CreateEventAsync(owner);
        using HttpResponseMessage accepted = await AllocateAsync(owner, first, variantId, 3);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);

        using HttpResponseMessage refused = await AllocateAsync(owner, second, variantId, 3);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        string body = await refused.Content.ReadAsStringAsync();
        Assert.Contains("AllocationExceedsAvailability", body, StringComparison.Ordinal);
        Assert.Contains("by 1", body, StringComparison.Ordinal);
        Assert.Empty((await GetAllocationsAsync(owner, second)).GetProperty("allocations").EnumerateArray());
        Assert.Single((await GetAllocationsAsync(owner, first)).GetProperty("allocations").EnumerateArray());
    }

    [Fact]
    public async Task PostAllocation_VariantWithNoWorkshopStock_ReturnsConflictAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: null);
        Guid eventId = await CreateEventAsync(owner);

        using HttpResponseMessage response = await AllocateAsync(owner, eventId, variantId, 1);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task PostAllocation_ExactlyTheAvailableQuantity_IsAcceptedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 5);
        Guid eventId = await CreateEventAsync(owner);

        using HttpResponseMessage response = await AllocateAsync(owner, eventId, variantId, 5);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task ReleaseAllocation_Reserved_SetsReleasedAndMakesTheQuantityAvailableToAnotherEventAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 5);
        Guid first = await CreateEventAsync(owner);
        Guid second = await CreateEventAsync(owner);
        using HttpResponseMessage reserved = await AllocateAsync(owner, first, variantId, 5);
        Assert.Equal(HttpStatusCode.Created, reserved.StatusCode);
        using HttpResponseMessage blocked = await AllocateAsync(owner, second, variantId, 1);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        (Guid allocationId, string etag) = await SingleAllocationAsync(owner, first);

        using HttpResponseMessage released = await SendAsync(owner, HttpMethod.Post, $"{AllocationRoute}/{allocationId}/release", ifMatch: etag);

        Assert.Equal(HttpStatusCode.NoContent, released.StatusCode);
        Assert.NotNull(released.Headers.ETag);
        Assert.NotEqual(etag, released.Headers.ETag!.Tag);
        JsonElement after = Assert.Single((await GetAllocationsAsync(owner, first)).GetProperty("allocations").EnumerateArray());
        Assert.Equal("Released", after.GetProperty("state").GetString());
        using HttpResponseMessage nowAvailable = await AllocateAsync(owner, second, variantId, 5);
        Assert.Equal(HttpStatusCode.Created, nowAvailable.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(5, await WorkshopQuantityAsync(verify, variantId));
        Assert.Equal(0, await verify.InventoryMovementLines.CountAsync(line => line.VariantId == variantId));
    }

    [Fact]
    public async Task ReleaseAllocation_StaleETag_ReturnsPreconditionFailedAndLeavesTheAllocationReservedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 5);
        Guid eventId = await CreateEventAsync(owner);
        using HttpResponseMessage created = await AllocateAsync(owner, eventId, variantId, 2);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        (Guid allocationId, string etag) = await SingleAllocationAsync(owner, eventId);
        await using (PenguinPlankDbContext other = _factory.CreateContext())
        {
            // Another writer changes the row after the caller read its ETag.
            await other.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE [InventoryAllocations] SET [UpdatedAtUtc] = SYSUTCDATETIME() WHERE [Id] = {allocationId}");
        }

        using HttpResponseMessage stale = await SendAsync(owner, HttpMethod.Post, $"{AllocationRoute}/{allocationId}/release", ifMatch: etag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        JsonElement after = Assert.Single((await GetAllocationsAsync(owner, eventId)).GetProperty("allocations").EnumerateArray());
        Assert.Equal("Reserved", after.GetProperty("state").GetString());
    }

    [Fact]
    public async Task ReleaseAllocation_ReleasedTwiceWithTheOldETag_ReturnsPreconditionFailedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 5);
        Guid eventId = await CreateEventAsync(owner);
        using HttpResponseMessage created = await AllocateAsync(owner, eventId, variantId, 2);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        (Guid allocationId, string etag) = await SingleAllocationAsync(owner, eventId);
        using HttpResponseMessage first = await SendAsync(owner, HttpMethod.Post, $"{AllocationRoute}/{allocationId}/release", ifMatch: etag);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        using HttpResponseMessage again = await SendAsync(owner, HttpMethod.Post, $"{AllocationRoute}/{allocationId}/release", ifMatch: etag);
        using HttpResponseMessage freshTag = await SendAsync(
            owner, HttpMethod.Post, $"{AllocationRoute}/{allocationId}/release", ifMatch: first.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, again.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, freshTag.StatusCode);
        Assert.Contains("IllegalStateTransition", await freshTag.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReleaseAllocation_MissingIfMatchOrUnknownIdOrStaff_ReturnsBadRequestNotFoundOrForbiddenAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 5);
        Guid eventId = await CreateEventAsync(owner);
        using HttpResponseMessage created = await AllocateAsync(owner, eventId, variantId, 2);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        (Guid allocationId, string etag) = await SingleAllocationAsync(owner, eventId);

        using HttpResponseMessage noIfMatch = await SendAsync(owner, HttpMethod.Post, $"{AllocationRoute}/{allocationId}/release");
        using HttpResponseMessage unknown = await SendAsync(owner, HttpMethod.Post, $"{AllocationRoute}/{Guid.NewGuid()}/release", ifMatch: etag);
        using HttpResponseMessage byStaff = await SendAsync(staff, HttpMethod.Post, $"{AllocationRoute}/{allocationId}/release", ifMatch: etag);

        Assert.Equal(HttpStatusCode.BadRequest, noIfMatch.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, byStaff.StatusCode);
    }

    [Fact]
    public async Task PostAllocation_RetryWithSameKey_ReturnsSameIdAndStoresOneAllocationAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        string key = Guid.NewGuid().ToString();

        using HttpResponseMessage first = await AllocateAsync(owner, eventId, variantId, 4, key: key);
        using HttpResponseMessage retry = await AllocateAsync(owner, eventId, variantId, 4, key: key);
        using HttpResponseMessage changed = await AllocateAsync(owner, eventId, variantId, 5, key: key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal(
            (await ReadJsonAsync(first)).GetProperty("id").GetGuid(),
            (await ReadJsonAsync(retry)).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Single((await GetAllocationsAsync(owner, eventId)).GetProperty("allocations").EnumerateArray());
    }

    [Fact]
    public async Task PostAllocation_InvalidRequests_ReturnBadRequestOrNotFoundAndStoreNothingAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);

        using HttpResponseMessage noKey = await AllocateAsync(owner, eventId, variantId, 1, key: null);
        using HttpResponseMessage zero = await AllocateAsync(owner, eventId, variantId, 0);
        using HttpResponseMessage negative = await AllocateAsync(owner, eventId, variantId, -3);
        using HttpResponseMessage noVariant = await SendAsync(owner, HttpMethod.Post, $"{EventRoute}/{eventId}/allocations", new { quantity = 1 }, key: Guid.NewGuid().ToString());
        using HttpResponseMessage unknownVariant = await AllocateAsync(owner, eventId, Guid.NewGuid(), 1);
        using HttpResponseMessage unknownEvent = await AllocateAsync(owner, Guid.NewGuid(), variantId, 1);

        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noVariant.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownVariant.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownEvent.StatusCode);
        Assert.Empty((await GetAllocationsAsync(owner, eventId)).GetProperty("allocations").EnumerateArray());
    }

    [Fact]
    public async Task PostAllocation_ArchivedVariant_ReturnsConflictAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10, active: false);
        Guid eventId = await CreateEventAsync(owner);

        using HttpResponseMessage response = await AllocateAsync(owner, eventId, variantId, 1);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("ArchivedRecord", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostAllocation_StaffOrAnonymous_IsRefusedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient staff = await NewStaffAsync();
        using HttpClient anonymous = _factory.CreateClient();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);

        using HttpResponseMessage byStaff = await AllocateAsync(staff, eventId, variantId, 1);
        using HttpResponseMessage unauthenticated = await anonymous.GetAsync($"{EventRoute}/{eventId}/allocations");
        using HttpResponseMessage staffRead = await staff.GetAsync($"{EventRoute}/{eventId}/allocations");

        Assert.Equal(HttpStatusCode.Forbidden, byStaff.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.OK, staffRead.StatusCode);
    }

    [Fact]
    public async Task PostAllocation_ConcurrentRequestsForOneVariant_NeverAllocateMoreThanTheStockAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid[] events = [.. await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => CreateEventAsync(owner)))];

        // Eight requests of 3 units against 10 in stock: at most three (9 units) can fit.
        Task<HttpResponseMessage>[] attempts =
        [
            .. Enumerable.Range(0, 8).Select(index => AllocateAsync(owner, events[index % events.Length], variantId, 3)),
        ];
        HttpResponseMessage[] responses = await Task.WhenAll(attempts);

        try
        {
            int created = responses.Count(response => response.StatusCode == HttpStatusCode.Created);
            int conflicts = responses.Count(response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(3, created);
            Assert.Equal(5, conflicts);
            await using PenguinPlankDbContext verify = _factory.CreateContext();
            int reserved = await verify.InventoryAllocations
                .Where(allocation => allocation.VariantId == variantId && allocation.State == AllocationState.Reserved)
                .SumAsync(allocation => allocation.AllocatedQuantity);
            Assert.Equal(9, reserved);
            Assert.Equal(10, await WorkshopQuantityAsync(verify, variantId));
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
    public async Task PostAllocation_ConcurrentRequestsForOnePiece_AcceptExactlyOneAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid variantId, Guid[] pieceIds) = await SeedSerializedVariantAsync(pieceCount: 1, soldPieceCount: 0);
        Guid[] events = [.. await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CreateEventAsync(owner)))];

        HttpResponseMessage[] responses = await Task.WhenAll(
            events.Select(eventId => AllocateAsync(owner, eventId, variantId, 1, pieceId: pieceIds[0])));

        try
        {
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            Assert.Equal(3, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
            await using PenguinPlankDbContext verify = _factory.CreateContext();
            Assert.Equal(1, await verify.InventoryAllocations.CountAsync(allocation => allocation.PieceId == pieceIds[0]));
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
    public async Task PostAllocation_PieceAlreadyAllocatedOrSold_ReturnsConflictAndAllowsAFreePieceAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid variantId, Guid[] pieceIds) = await SeedSerializedVariantAsync(pieceCount: 3, soldPieceCount: 1);
        Guid first = await CreateEventAsync(owner);
        Guid second = await CreateEventAsync(owner);
        Guid sold = pieceIds[0];
        Guid contested = pieceIds[1];
        Guid free = pieceIds[2];
        using HttpResponseMessage allocated = await AllocateAsync(owner, first, variantId, 1, pieceId: contested);
        Assert.Equal(HttpStatusCode.Created, allocated.StatusCode);

        using HttpResponseMessage again = await AllocateAsync(owner, second, variantId, 1, pieceId: contested);
        using HttpResponseMessage soldPiece = await AllocateAsync(owner, second, variantId, 1, pieceId: sold);
        using HttpResponseMessage twoUnits = await AllocateAsync(owner, second, variantId, 2, pieceId: free);
        using HttpResponseMessage freePiece = await AllocateAsync(owner, second, variantId, 1, pieceId: free);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("SerializedPieceUnavailable", await again.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, soldPiece.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, twoUnits.StatusCode);
        Assert.Equal(HttpStatusCode.Created, freePiece.StatusCode);
    }

    [Fact]
    public async Task PostAllocation_ReleasedPiece_CanBeAllocatedToAnotherEventAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid variantId, Guid[] pieceIds) = await SeedSerializedVariantAsync(pieceCount: 1, soldPieceCount: 0);
        Guid first = await CreateEventAsync(owner);
        Guid second = await CreateEventAsync(owner);
        using HttpResponseMessage created = await AllocateAsync(owner, first, variantId, 1, pieceId: pieceIds[0]);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        (Guid allocationId, string etag) = await SingleAllocationAsync(owner, first);
        using HttpResponseMessage released = await SendAsync(owner, HttpMethod.Post, $"{AllocationRoute}/{allocationId}/release", ifMatch: etag);
        Assert.Equal(HttpStatusCode.NoContent, released.StatusCode);

        using HttpResponseMessage reallocated = await AllocateAsync(owner, second, variantId, 1, pieceId: pieceIds[0]);

        Assert.Equal(HttpStatusCode.Created, reallocated.StatusCode);
    }

    [Fact]
    public async Task GetAllocations_WithPackingPlan_ShowsPlannedAllocatedPackedAndShortagePerVariantAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 3);
        Guid eventId = await CreateEventAsync(owner);
        await SeedPackingLineAsync(eventId, variantId, planned: 6, packed: 2);
        using HttpResponseMessage created = await AllocateAsync(owner, eventId, variantId, 3);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        JsonElement list = await GetAllocationsAsync(owner, eventId);

        Assert.Equal(eventId, list.GetProperty("eventId").GetGuid());
        JsonElement variant = Assert.Single(list.GetProperty("variants").EnumerateArray());
        Assert.Equal(variantId, variant.GetProperty("variantId").GetGuid());
        Assert.Equal(6, variant.GetProperty("plannedQuantity").GetInt32());
        Assert.Equal(3, variant.GetProperty("allocatedQuantity").GetInt32());
        Assert.Equal(2, variant.GetProperty("packedQuantity").GetInt32());

        // 3 still reserved for this Event and nothing else unreserved: 6 planned - 2 packed - 3 = 1 short.
        Assert.Equal(1, variant.GetProperty("shortageQuantity").GetInt32());
        Assert.Equal("Walnut tray", variant.GetProperty("label").GetString());
    }

    [Fact]
    public async Task GetAllocations_ReleasedAllocation_IsListedButNotCountedAsAllocatedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 3);
        Guid eventId = await CreateEventAsync(owner);
        await SeedPackingLineAsync(eventId, variantId, planned: 2, packed: 0);
        using HttpResponseMessage created = await AllocateAsync(owner, eventId, variantId, 2);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        (Guid allocationId, string etag) = await SingleAllocationAsync(owner, eventId);
        using HttpResponseMessage released = await SendAsync(owner, HttpMethod.Post, $"{AllocationRoute}/{allocationId}/release", ifMatch: etag);
        Assert.Equal(HttpStatusCode.NoContent, released.StatusCode);

        JsonElement list = await GetAllocationsAsync(owner, eventId);

        JsonElement variant = Assert.Single(list.GetProperty("variants").EnumerateArray());
        Assert.Equal(0, variant.GetProperty("allocatedQuantity").GetInt32());

        // The 3 on hand are unreserved again, so 2 planned are covered.
        Assert.Equal(0, variant.GetProperty("shortageQuantity").GetInt32());
        Assert.Single(list.GetProperty("allocations").EnumerateArray());
    }

    [Fact]
    public async Task GetAllocations_UnknownEvent_ReturnsNotFoundAndNewEventReturnsEmptyListsAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateEventAsync(owner);

        using HttpResponseMessage unknown = await owner.GetAsync($"{EventRoute}/{Guid.NewGuid()}/allocations");
        JsonElement empty = await GetAllocationsAsync(owner, eventId);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Empty(empty.GetProperty("variants").EnumerateArray());
        Assert.Empty(empty.GetProperty("allocations").EnumerateArray());
    }

    [Fact]
    public async Task InventoryAllocations_ZeroQuantity_IsRejectedByTheDatabaseAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateEventAsync(owner);
        await using PenguinPlankDbContext context = _factory.CreateContext();
        context.InventoryAllocations.Add(new InventoryAllocation
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            VariantId = Guid.NewGuid(),
            AllocatedQuantity = 0,
            State = AllocationState.Reserved,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        object? body = null,
        string? key = null,
        string? ifMatch = null)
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

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> AllocateAsync(
        HttpClient client,
        Guid eventId,
        Guid variantId,
        int quantity,
        Guid? pieceId = null,
        string? key = "")
    {
        string? idempotencyKey = key is null ? null : key.Length == 0 ? Guid.NewGuid().ToString() : key;
        return SendAsync(
            client,
            HttpMethod.Post,
            $"{EventRoute}/{eventId}/allocations",
            new { variantId, pieceId, quantity },
            key: idempotencyKey);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private static async Task<JsonElement> GetAllocationsAsync(HttpClient client, Guid eventId)
    {
        using HttpResponseMessage response = await client.GetAsync($"{EventRoute}/{eventId}/allocations");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static async Task<(Guid AllocationId, string ETag)> SingleAllocationAsync(HttpClient client, Guid eventId)
    {
        JsonElement allocation = Assert.Single((await GetAllocationsAsync(client, eventId)).GetProperty("allocations").EnumerateArray());
        return (allocation.GetProperty("allocationId").GetGuid(), allocation.GetProperty("eTag").GetString()!);
    }

    private static async Task<int> WorkshopQuantityAsync(PenguinPlankDbContext context, Guid variantId) =>
        await context.InventoryBalances
            .Where(balance => balance.VariantId == variantId && balance.LocationId == s_workshop)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();

    private static async Task<Guid> CreateEventAsync(HttpClient owner)
    {
        string date = new DateOnly(2031, 6, 7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        object body = new
        {
            name = $"Allocation market {Guid.NewGuid():N}",
            venue = "Pier 39",
            timezone = "America/Los_Angeles",
            start = $"{date}T09:00:00",
            end = $"{date}T17:00:00",
        };
        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, EventRoute, body, key: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> SeedVariantAsync(TrackingMode trackingMode, int? workshopQuantity, bool active = true)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        ProductVariant variant = NewVariant(context, trackingMode, active);
        if (workshopQuantity is int quantity)
        {
            context.InventoryBalances.Add(NewBalance(variant.Id, quantity));
        }

        await context.SaveChangesAsync();
        return variant.Id;
    }

    private async Task<(Guid VariantId, Guid[] PieceIds)> SeedSerializedVariantAsync(int pieceCount, int soldPieceCount)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        ProductVariant variant = NewVariant(context, TrackingMode.Serialized, active: true);
        context.InventoryBalances.Add(NewBalance(variant.Id, pieceCount));
        ProductPiece[] pieces =
        [
            .. Enumerable.Range(0, pieceCount).Select(index => new ProductPiece
            {
                Id = Guid.NewGuid(),
                VariantId = variant.Id,
                ActiveFlag = true,
                CurrentLocationId = s_workshop,
                SaleDisposition = index < soldPieceCount ? SaleDisposition.Sold : SaleDisposition.None,
            }),
        ];
        context.ProductPieces.AddRange(pieces);
        await context.SaveChangesAsync();
        return (variant.Id, [.. pieces.Select(piece => piece.Id)]);
    }

    private async Task SeedPackingLineAsync(Guid eventId, Guid variantId, int planned, int packed)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        context.EventPackingItems.Add(new EventPackingItem
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            ReferenceType = PackingItemKindNames.ToStored(PackingItemKind.Product),
            ReferenceId = variantId,
            PlannedQuantity = planned,
            ActualQuantity = packed,
        });
        await context.SaveChangesAsync();
    }

    private static ProductVariant NewVariant(PenguinPlankDbContext context, TrackingMode trackingMode, bool active)
    {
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
            TrackingMode = trackingMode,
            UnitOfMeasure = "each",
            ActiveFlag = active,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        return variant;
    }

    private static InventoryBalance NewBalance(Guid variantId, int quantity) =>
        new()
        {
            Id = Guid.NewGuid(),
            VariantId = variantId,
            LocationId = s_workshop,
            Quantity = quantity,
        };

    private Task<HttpClient> NewStaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);
}
