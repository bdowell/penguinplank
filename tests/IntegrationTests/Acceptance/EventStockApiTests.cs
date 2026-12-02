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
/// End-to-end tests of the pack, check, return-stock and cancel endpoints over the real HTTP pipeline and an isolated
/// SQL Server database: one deduction per pack, retry replay, over-pack refusal, rollback of the transfer when the pack
/// record fails, checklist commands that never touch stock, partial returns, and cancellation that releases
/// allocations and holds the final status until stock is returned (requirements 8.1 to 8.12).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class EventStockApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string EventRoute = "/api/v1/events";
    private const string ItemRoute = "/api/v1/packing-items";
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;

    private readonly AcceptanceApiFactory _factory;

    public EventStockApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostPack_WithinPlanAndAllocation_TransfersOnceAndDrawsTheAllocationDownAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 4);

        using HttpResponseMessage response = await PackAsync(owner, itemId, 4);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Guid movementId = (await ReadJsonAsync(response)).GetProperty("movementId").GetGuid();
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Guid eventLocation = await EventLocationIdAsync(verify, eventId);
        Assert.Equal(6, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(4, await QuantityAsync(verify, variantId, eventLocation));
        InventoryAllocation allocation = await verify.InventoryAllocations.SingleAsync(candidate => candidate.EventId == eventId);
        Assert.Equal(4, allocation.FulfilledQuantity);
        Assert.Equal(AllocationState.Fulfilled, allocation.State);
        EventPackingItem item = await verify.EventPackingItems.SingleAsync(candidate => candidate.Id == itemId);
        Assert.Equal(4, item.ActualQuantity);
        Assert.Equal(allocation.Id, item.AllocationId);
        InventoryMovement movement = await verify.InventoryMovements.SingleAsync(candidate => candidate.Id == movementId);
        Assert.Equal("Transfer", movement.MovementType);
        Assert.Equal(s_workshop, movement.SourceLocationId);
        Assert.Equal(eventLocation, movement.DestinationLocationId);
        Assert.Equal(1, await verify.InventoryMovementLines.CountAsync(line => line.InventoryMovementId == movementId));
    }

    [Fact]
    public async Task PostPack_InTwoSteps_KeepsTheAllocationReservedUntilItIsFulfilledAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 4);

        using HttpResponseMessage first = await PackAsync(owner, itemId, 1);
        await using (PenguinPlankDbContext midway = _factory.CreateContext())
        {
            InventoryAllocation partial = await midway.InventoryAllocations.SingleAsync(candidate => candidate.EventId == eventId);
            Assert.Equal(1, partial.FulfilledQuantity);
            Assert.Equal(AllocationState.Reserved, partial.State);
        }

        using HttpResponseMessage second = await PackAsync(owner, itemId, 3);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        InventoryAllocation done = await verify.InventoryAllocations.SingleAsync(candidate => candidate.EventId == eventId);
        Assert.Equal(AllocationState.Fulfilled, done.State);
        Assert.Equal(6, await QuantityAsync(verify, variantId, s_workshop));
    }

    [Fact]
    public async Task PostPack_RetryWithTheSameKey_ReturnsTheSameMovementAndDeductsOnlyOnceAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 4);
        string key = Guid.NewGuid().ToString();

        using HttpResponseMessage first = await PackAsync(owner, itemId, 3, key: key);
        using HttpResponseMessage retry = await PackAsync(owner, itemId, 3, key: key);
        using HttpResponseMessage changed = await PackAsync(owner, itemId, 2, key: key);

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(
            (await ReadJsonAsync(first)).GetProperty("movementId").GetGuid(),
            (await ReadJsonAsync(retry)).GetProperty("movementId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(7, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(3, (await verify.EventPackingItems.SingleAsync(candidate => candidate.Id == itemId)).ActualQuantity);
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.SourceLocationId == s_workshop && movement.Reason!.Contains(eventId.ToString())));
    }

    [Fact]
    public async Task PostPack_MoreThanThePlannedAllocatedOrStockedQuantity_IsRefusedAndChangesNothingAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 2);

        using HttpResponseMessage overPlan = await PackAsync(owner, itemId, 5);
        using HttpResponseMessage overAllocation = await PackAsync(owner, itemId, 3);
        using HttpResponseMessage zero = await PackAsync(owner, itemId, 0);
        using HttpResponseMessage noKey = await PackAsync(owner, itemId, 1, key: null);

        Assert.Equal(HttpStatusCode.BadRequest, overPlan.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, overAllocation.StatusCode);
        Assert.Contains("AllocationExceedsAvailability", await overAllocation.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        await AssertNothingPackedAsync(eventId, variantId, itemId, expectedWorkshop: 10);
    }

    [Fact]
    public async Task PostPack_PlanAndAllocationExceedTheWorkshopStock_IsRefusedAsInsufficientStockAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 2);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 2);
        await using (PenguinPlankDbContext shrink = _factory.CreateContext())
        {
            // Stock lost after the allocation was made: the allocation still says 2, the shelf now holds 1.
            await shrink.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE [InventoryBalances] SET [Quantity] = 1 WHERE [VariantId] = {variantId} AND [LocationId] = {s_workshop}");
        }

        using HttpResponseMessage response = await PackAsync(owner, itemId, 2);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("InsufficientStock", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await AssertNothingPackedAsync(eventId, variantId, itemId, expectedWorkshop: 1);
    }

    [Fact]
    public async Task PostPack_RecordingThePackFailsAfterTheTransfer_RollsTheWholeCommandBackAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 4);
        string constraint = $"CK_Test_FailPack_{Guid.NewGuid():N}";

        // A constraint that only this item's packed quantity violates makes the pack record fail after the transfer.
        await using (PenguinPlankDbContext setup = _factory.CreateContext())
        {
            // DDL cannot take parameters. Both values are generated by this test, never supplied by a caller.
            string addConstraint =
                $"ALTER TABLE [EventPackingItems] WITH NOCHECK ADD CONSTRAINT [{constraint}] CHECK ([Id] <> '{itemId}' OR [ActualQuantity] = 0)";
            await setup.Database.ExecuteSqlRawAsync(addConstraint);
        }

        try
        {
            using HttpResponseMessage response = await PackAsync(owner, itemId, 2);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }
        finally
        {
            await using PenguinPlankDbContext cleanup = _factory.CreateContext();
            string dropConstraint = $"ALTER TABLE [EventPackingItems] DROP CONSTRAINT [{constraint}]";
            await cleanup.Database.ExecuteSqlRawAsync(dropConstraint);
        }

        await AssertNothingPackedAsync(eventId, variantId, itemId, expectedWorkshop: 10);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(0, await verify.InventoryMovements.CountAsync(movement => movement.Reason!.Contains(eventId.ToString())));
    }

    [Fact]
    public async Task PostPack_ConcurrentCommandsAgainstOneAllocation_NeverPackMoreThanTheAllocationAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 8);
        await AllocateAsync(owner, eventId, variantId, 4);

        HttpResponseMessage[] responses = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => PackAsync(owner, itemId, 3)));

        try
        {
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
            await using PenguinPlankDbContext verify = _factory.CreateContext();
            Assert.Equal(3, (await verify.EventPackingItems.SingleAsync(candidate => candidate.Id == itemId)).ActualQuantity);
            Assert.Equal(7, await QuantityAsync(verify, variantId, s_workshop));
            Assert.Equal(3, (await verify.InventoryAllocations.SingleAsync(candidate => candidate.EventId == eventId)).FulfilledQuantity);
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
    public async Task PostPack_SerializedPiece_MovesThePieceToTheEventLocationInTheSameTransactionAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid variantId, Guid[] pieceIds) = await SeedSerializedVariantAsync(pieceCount: 2);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 1);
        using HttpResponseMessage allocated = await SendAsync(
            owner,
            HttpMethod.Post,
            $"{EventRoute}/{eventId}/allocations",
            new { variantId, pieceId = pieceIds[0], quantity = 1 },
            key: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, allocated.StatusCode);

        using HttpResponseMessage withoutPiece = await PackAsync(owner, itemId, 1);
        using HttpResponseMessage wrongPiece = await PackAsync(owner, itemId, 1, pieceIds: [pieceIds[1]]);
        using HttpResponseMessage response = await PackAsync(owner, itemId, 1, pieceIds: [pieceIds[0]]);

        Assert.Equal(HttpStatusCode.BadRequest, withoutPiece.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, wrongPiece.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Guid eventLocation = await EventLocationIdAsync(verify, eventId);
        Assert.Equal(eventLocation, (await verify.ProductPieces.SingleAsync(piece => piece.Id == pieceIds[0])).CurrentLocationId);
        Assert.Equal(s_workshop, (await verify.ProductPieces.SingleAsync(piece => piece.Id == pieceIds[1])).CurrentLocationId);
    }

    [Fact]
    public async Task PostPack_StaffAnonymousAndUnknownItem_AreAuthorizedAndNotFoundAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient staff = await NewStaffAsync();
        using HttpClient anonymous = _factory.CreateClient();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 4);

        using HttpResponseMessage byStaff = await PackAsync(staff, itemId, 1);
        using HttpResponseMessage unauthenticated = await anonymous.PostAsJsonAsync($"{ItemRoute}/{itemId}/pack", new { quantity = 1 });
        using HttpResponseMessage unknown = await PackAsync(owner, Guid.NewGuid(), 1);

        Assert.Equal(HttpStatusCode.OK, byStaff.StatusCode);
        Assert.True(unauthenticated.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task PostCheck_ProductLine_RecordsTheStateWithoutAnyLedgerEntryOrBalanceChangeAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 4);
        (string etag, _) = await ItemAsync(owner, eventId, itemId);

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, $"{ItemRoute}/{itemId}/check", new { isChecked = true }, ifMatch: etag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        EventPackingItem item = await verify.EventPackingItems.SingleAsync(candidate => candidate.Id == itemId);
        Assert.True(item.IsChecked);
        Assert.Equal(0, item.ActualQuantity);
        Assert.Equal(10, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(0, await verify.InventoryMovements.CountAsync(movement => movement.Reason!.Contains(eventId.ToString())));
        Assert.Equal(AllocationState.Reserved, (await verify.InventoryAllocations.SingleAsync(candidate => candidate.EventId == eventId)).State);
    }

    [Fact]
    public async Task PostCheck_EquipmentAndConsumableLines_NeverCreateStockAndConsumablesRecordTheirQuantityAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateEventAsync(owner);
        Guid equipmentId = await SeedOtherLineAsync(eventId, PackingItemKind.Equipment, planned: 1);
        Guid consumableId = await SeedOtherLineAsync(eventId, PackingItemKind.Consumable, planned: 20);
        (string equipmentTag, _) = await ItemAsync(owner, eventId, equipmentId);
        (string consumableTag, _) = await ItemAsync(owner, eventId, consumableId);

        using HttpResponseMessage equipmentQuantity = await SendAsync(owner, HttpMethod.Post, $"{ItemRoute}/{equipmentId}/check", new { isChecked = true, packedQuantity = 1 }, ifMatch: equipmentTag);
        using HttpResponseMessage equipment = await SendAsync(owner, HttpMethod.Post, $"{ItemRoute}/{equipmentId}/check", new { isChecked = true }, ifMatch: equipmentTag);
        using HttpResponseMessage consumable = await SendAsync(owner, HttpMethod.Post, $"{ItemRoute}/{consumableId}/check", new { isChecked = true, packedQuantity = 18 }, ifMatch: consumableTag);
        using HttpResponseMessage packEquipment = await PackAsync(owner, equipmentId, 1);

        Assert.Equal(HttpStatusCode.BadRequest, equipmentQuantity.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, equipment.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, consumable.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, packEquipment.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.True((await verify.EventPackingItems.SingleAsync(candidate => candidate.Id == equipmentId)).IsChecked);
        EventPackingItem packed = await verify.EventPackingItems.SingleAsync(candidate => candidate.Id == consumableId);
        Assert.Equal(18, packed.ActualQuantity);
        Assert.True(packed.IsChecked);
        Guid eventLocation = await EventLocationIdAsync(verify, eventId);
        Assert.Equal(0, await verify.InventoryBalances.CountAsync(balance => balance.LocationId == eventLocation));
        Assert.Equal(0, await verify.InventoryMovements.CountAsync(movement => movement.Reason!.Contains(eventId.ToString())));
    }

    [Fact]
    public async Task PostCheck_StaleMissingOrUnknown_ReturnsPreconditionFailedBadRequestOrNotFoundAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedOtherLineAsync(eventId, PackingItemKind.Equipment, planned: 1);
        (string etag, _) = await ItemAsync(owner, eventId, itemId);
        using HttpResponseMessage first = await SendAsync(owner, HttpMethod.Post, $"{ItemRoute}/{itemId}/check", new { isChecked = true }, ifMatch: etag);

        using HttpResponseMessage stale = await SendAsync(owner, HttpMethod.Post, $"{ItemRoute}/{itemId}/check", new { isChecked = false }, ifMatch: etag);
        using HttpResponseMessage noIfMatch = await SendAsync(owner, HttpMethod.Post, $"{ItemRoute}/{itemId}/check", new { isChecked = false });
        using HttpResponseMessage noBody = await SendAsync(owner, HttpMethod.Post, $"{ItemRoute}/{itemId}/check", new { }, ifMatch: first.Headers.ETag!.Tag);
        using HttpResponseMessage unknown = await SendAsync(owner, HttpMethod.Post, $"{ItemRoute}/{Guid.NewGuid()}/check", new { isChecked = true }, ifMatch: etag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noIfMatch.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noBody.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task PostReturnStock_PartialQuantity_MovesItBackAndRefusesMoreThanTheEventLocationHoldsAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 4);
        using HttpResponseMessage packed = await PackAsync(owner, itemId, 4);
        Assert.Equal(HttpStatusCode.OK, packed.StatusCode);

        using HttpResponseMessage partial = await ReturnAsync(owner, eventId, variantId, 1);
        using HttpResponseMessage tooMuch = await ReturnAsync(owner, eventId, variantId, 4);

        Assert.Equal(HttpStatusCode.OK, partial.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        Assert.Contains("InsufficientStock", await tooMuch.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Guid eventLocation = await EventLocationIdAsync(verify, eventId);
        Assert.Equal(7, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(3, await QuantityAsync(verify, variantId, eventLocation));
    }

    [Fact]
    public async Task PostReturnStock_RetryWithTheSameKey_ReturnsTheSameMovementAndMovesStockOnceAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 4);
        using HttpResponseMessage packed = await PackAsync(owner, itemId, 4);
        Assert.Equal(HttpStatusCode.OK, packed.StatusCode);
        string key = Guid.NewGuid().ToString();

        using HttpResponseMessage first = await ReturnAsync(owner, eventId, variantId, 2, key: key);
        using HttpResponseMessage retry = await ReturnAsync(owner, eventId, variantId, 2, key: key);
        using HttpResponseMessage noKey = await ReturnAsync(owner, eventId, variantId, 1, key: null);
        using HttpResponseMessage noLines = await SendAsync(owner, HttpMethod.Post, $"{EventRoute}/{eventId}/return-stock", new { lines = Array.Empty<object>() }, key: Guid.NewGuid().ToString());
        using HttpResponseMessage unknownEvent = await ReturnAsync(owner, Guid.NewGuid(), variantId, 1);

        Assert.Equal(
            (await ReadJsonAsync(first)).GetProperty("movementId").GetGuid(),
            (await ReadJsonAsync(retry)).GetProperty("movementId").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noLines.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownEvent.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(8, await QuantityAsync(verify, variantId, s_workshop));
    }

    [Fact]
    public async Task PostCancel_NoStockAtTheEventLocation_ReleasesUnfulfilledAllocationsAndCancelsTheEventAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        await AllocateAsync(owner, eventId, variantId, 4);

        using HttpResponseMessage response = await CancelAsync(owner, eventId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await ReadJsonAsync(response);
        Assert.True(body.GetProperty("isCanceled").GetBoolean());
        Assert.Empty(body.GetProperty("stockToReturn").EnumerateArray());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal("Canceled", (await verify.Events.SingleAsync(candidate => candidate.Id == eventId)).Status);
        Assert.Equal(AllocationState.Released, (await verify.InventoryAllocations.SingleAsync(candidate => candidate.EventId == eventId)).State);
        Assert.Equal(10, await QuantityAsync(verify, variantId, s_workshop));
    }

    [Fact]
    public async Task PostCancel_StockRemainsAtTheEventLocation_ListsItHoldsTheStatusAndFinishesAfterTheReturnAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 4);
        using HttpResponseMessage packed = await PackAsync(owner, itemId, 2);
        Assert.Equal(HttpStatusCode.OK, packed.StatusCode);
        string key = Guid.NewGuid().ToString();

        using HttpResponseMessage pending = await CancelAsync(owner, eventId, key);
        using HttpResponseMessage pendingRetry = await CancelAsync(owner, eventId, key);

        Assert.Equal(HttpStatusCode.OK, pending.StatusCode);
        JsonElement body = await ReadJsonAsync(pending);
        Assert.False(body.GetProperty("isCanceled").GetBoolean());
        JsonElement line = Assert.Single(body.GetProperty("stockToReturn").EnumerateArray());
        Assert.Equal(variantId, line.GetProperty("variantId").GetGuid());
        Assert.Equal(2, line.GetProperty("quantity").GetInt32());
        Assert.False((await ReadJsonAsync(pendingRetry)).GetProperty("isCanceled").GetBoolean());
        await using (PenguinPlankDbContext midway = _factory.CreateContext())
        {
            Guid eventLocation = await EventLocationIdAsync(midway, eventId);
            Assert.NotEqual("Canceled", (await midway.Events.SingleAsync(candidate => candidate.Id == eventId)).Status);
            Assert.Equal(AllocationState.Released, (await midway.InventoryAllocations.SingleAsync(candidate => candidate.EventId == eventId)).State);
            Assert.Equal(2, await QuantityAsync(midway, variantId, eventLocation));
            Assert.Equal(8, await QuantityAsync(midway, variantId, s_workshop));
        }

        using HttpResponseMessage returned = await ReturnAsync(owner, eventId, variantId, 2);
        using HttpResponseMessage final = await CancelAsync(owner, eventId);

        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        Assert.True((await ReadJsonAsync(final)).GetProperty("isCanceled").GetBoolean());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal("Canceled", (await verify.Events.SingleAsync(candidate => candidate.Id == eventId)).Status);
        Assert.Equal(10, await QuantityAsync(verify, variantId, s_workshop));
    }

    [Fact]
    public async Task PostStatus_CanceledWhileStockRemains_CannotBypassTheCancelRulesAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid itemId = await SeedProductLineAsync(eventId, variantId, planned: 4);
        await AllocateAsync(owner, eventId, variantId, 4);
        using HttpResponseMessage packed = await PackAsync(owner, itemId, 2);
        Assert.Equal(HttpStatusCode.OK, packed.StatusCode);

        using HttpResponseMessage blocked = await ChangeStatusAsync(owner, eventId, "Canceled");

        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("still to return", await blocked.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        await using (PenguinPlankDbContext midway = _factory.CreateContext())
        {
            Assert.NotEqual("Canceled", (await midway.Events.SingleAsync(candidate => candidate.Id == eventId)).Status);
        }

        using HttpResponseMessage returned = await ReturnAsync(owner, eventId, variantId, 2);
        using HttpResponseMessage allowed = await ChangeStatusAsync(owner, eventId, "Canceled");

        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal("Canceled", (await verify.Events.SingleAsync(candidate => candidate.Id == eventId)).Status);
    }

    [Fact]
    public async Task PostCancel_AlreadyCanceledUnknownEventOrMissingKey_IsRefusedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateEventAsync(owner);
        using HttpResponseMessage first = await CancelAsync(owner, eventId);

        using HttpResponseMessage again = await CancelAsync(owner, eventId);
        using HttpResponseMessage unknown = await CancelAsync(owner, Guid.NewGuid());
        using HttpResponseMessage noKey = await CancelAsync(owner, eventId, key: null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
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

    private static Task<HttpResponseMessage> PackAsync(
        HttpClient client,
        Guid itemId,
        int quantity,
        string? key = "",
        Guid[]? pieceIds = null) =>
        SendAsync(
            client,
            HttpMethod.Post,
            $"{ItemRoute}/{itemId}/pack",
            new { quantity, pieceIds },
            key: NewKey(key));

    private static Task<HttpResponseMessage> ReturnAsync(HttpClient client, Guid eventId, Guid variantId, int quantity, string? key = "") =>
        SendAsync(
            client,
            HttpMethod.Post,
            $"{EventRoute}/{eventId}/return-stock",
            new { lines = new[] { new { variantId, quantity } } },
            key: NewKey(key));

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, Guid eventId, string? key = "") =>
        SendAsync(client, HttpMethod.Post, $"{EventRoute}/{eventId}/cancel", key: NewKey(key));

    private static async Task<HttpResponseMessage> ChangeStatusAsync(HttpClient client, Guid eventId, string status)
    {
        using HttpResponseMessage read = await client.GetAsync($"{EventRoute}/{eventId}");
        string etag = read.Headers.ETag!.Tag;
        return await SendAsync(client, HttpMethod.Post, $"{EventRoute}/{eventId}/status", new { status }, ifMatch: etag);
    }

    private static string? NewKey(string? key) => key is null ? null : key.Length == 0 ? Guid.NewGuid().ToString() : key;

    private static async Task AllocateAsync(HttpClient owner, Guid eventId, Guid variantId, int quantity)
    {
        using HttpResponseMessage response = await SendAsync(
            owner,
            HttpMethod.Post,
            $"{EventRoute}/{eventId}/allocations",
            new { variantId, quantity },
            key: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private static async Task<(string ETag, JsonElement Item)> ItemAsync(HttpClient client, Guid eventId, Guid itemId)
    {
        using HttpResponseMessage response = await client.GetAsync($"{EventRoute}/{eventId}/packing-items");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement root = await ReadJsonAsync(response);
        foreach (string list in new[] { "products", "consumables", "equipment" })
        {
            foreach (JsonElement item in root.GetProperty(list).EnumerateArray())
            {
                if (item.GetProperty("itemId").GetGuid() == itemId)
                {
                    return (item.GetProperty("eTag").GetString()!, item);
                }
            }
        }

        throw new InvalidOperationException("The packing item was not listed.");
    }

    private static async Task<Guid> EventLocationIdAsync(PenguinPlankDbContext context, Guid eventId) =>
        await context.Locations
            .Where(location => location.Type == LocationType.Event && location.EventId == eventId)
            .Select(location => location.Id)
            .SingleAsync();

    private static async Task<int> QuantityAsync(PenguinPlankDbContext context, Guid variantId, Guid locationId) =>
        await context.InventoryBalances
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();

    private async Task AssertNothingPackedAsync(Guid eventId, Guid variantId, Guid itemId, int expectedWorkshop)
    {
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Guid eventLocation = await EventLocationIdAsync(verify, eventId);
        Assert.Equal(expectedWorkshop, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(0, await QuantityAsync(verify, variantId, eventLocation));
        EventPackingItem item = await verify.EventPackingItems.SingleAsync(candidate => candidate.Id == itemId);
        Assert.Equal(0, item.ActualQuantity);
        Assert.All(
            await verify.InventoryAllocations.Where(allocation => allocation.EventId == eventId).ToListAsync(),
            allocation =>
            {
                Assert.Equal(0, allocation.FulfilledQuantity);
                Assert.Equal(AllocationState.Reserved, allocation.State);
            });
        Assert.Equal(0, await verify.InventoryMovements.CountAsync(movement => movement.Reason!.Contains(eventId.ToString())));
    }

    private static async Task<Guid> CreateEventAsync(HttpClient owner)
    {
        string date = new DateOnly(2031, 6, 7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        object body = new
        {
            name = $"Stock market {Guid.NewGuid():N}",
            venue = "Pier 39",
            timezone = "America/Los_Angeles",
            start = $"{date}T09:00:00",
            end = $"{date}T17:00:00",
        };
        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, EventRoute, body, key: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> SeedVariantAsync(TrackingMode trackingMode, int workshopQuantity)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        ProductVariant variant = NewVariant(context, trackingMode);
        context.InventoryBalances.Add(NewBalance(variant.Id, workshopQuantity));
        await context.SaveChangesAsync();
        return variant.Id;
    }

    private async Task<(Guid VariantId, Guid[] PieceIds)> SeedSerializedVariantAsync(int pieceCount)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        ProductVariant variant = NewVariant(context, TrackingMode.Serialized);
        context.InventoryBalances.Add(NewBalance(variant.Id, pieceCount));
        ProductPiece[] pieces =
        [
            .. Enumerable.Range(0, pieceCount).Select(_ => new ProductPiece
            {
                Id = Guid.NewGuid(),
                VariantId = variant.Id,
                ActiveFlag = true,
                CurrentLocationId = s_workshop,
                SaleDisposition = SaleDisposition.None,
            }),
        ];
        context.ProductPieces.AddRange(pieces);
        await context.SaveChangesAsync();
        return (variant.Id, [.. pieces.Select(piece => piece.Id)]);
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

    private async Task<Guid> SeedOtherLineAsync(Guid eventId, PackingItemKind kind, int planned)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var item = new EventPackingItem
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            ReferenceType = PackingItemKindNames.ToStored(kind),
            DisplayName = kind == PackingItemKind.Consumable ? "Tissue paper" : null,
            ReferenceId = kind == PackingItemKind.Consumable ? null : Guid.NewGuid(),
            PlannedQuantity = planned,
            ActualQuantity = 0,
        };
        context.EventPackingItems.Add(item);
        await context.SaveChangesAsync();
        return item.Id;
    }

    private static ProductVariant NewVariant(PenguinPlankDbContext context, TrackingMode trackingMode)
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
            ActiveFlag = true,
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
