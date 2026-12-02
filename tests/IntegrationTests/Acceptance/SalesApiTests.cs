using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of <c>POST /sales</c>, <c>GET /sales/{id}</c>, <c>POST /sales/{id}/returns</c> (returns:
/// requirements 10.1 to 10.7 and 10.13) and <c>POST /sales/{id}/reversal</c> (requirements 10.8 to 10.13) over the real HTTP pipeline and an isolated SQL
/// Server database: one transaction for the sale, its lines and the Sale movement, all-or-nothing multi-line sales,
/// retry replay and conflict, one Sold disposition per serialized piece, closed Events, archived records, the Staff
/// view without cost fields, and card details never stored (requirements 9.1 to 9.15, 12.10). The acceptance database
/// is separate from the shared schema database, so these rows never reach the tests that assert it holds no sales.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class SalesApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string SalesRoute = "/api/v1/sales";
    private const string EventRoute = "/api/v1/events";
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;

    private readonly AcceptanceApiFactory _factory;

    public SalesApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostSales_QuantityVariant_RecordsOneSaleAndShowsStaffNoCostFieldsAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);

        using HttpResponseMessage response = await PostSaleAsync(
            staff,
            SaleBody(s_workshop, Line(variantId, 3, unitPrice: 10.005m, tax: 0.825m)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        JsonElement body = await ReadJsonAsync(response);
        Guid saleId = body.GetProperty("saleId").GetGuid();
        Assert.Equal($"{SalesRoute}/{saleId}", response.Headers.Location!.OriginalString);
        Assert.Equal(30.03m, body.GetProperty("subtotal").GetDecimal());
        Assert.Equal(0.83m, body.GetProperty("taxTotal").GetDecimal());
        Assert.Equal(30.86m, body.GetProperty("grandTotal").GetDecimal());
        Assert.Equal("Card", body.GetProperty("paymentMethod").GetString());
        Assert.Equal(s_workshop, body.GetProperty("locationId").GetGuid());
        AssertNoCostFields(body);

        using HttpResponseMessage read = await staff.GetAsync($"{SalesRoute}/{saleId}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        JsonElement stored = await ReadJsonAsync(read);
        AssertNoCostFields(stored);
        JsonElement line = Assert.Single(stored.GetProperty("lines").EnumerateArray());
        Assert.Equal(10.01m, line.GetProperty("unitPrice").GetDecimal());
        Assert.Equal(3, line.GetProperty("quantity").GetInt32());

        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Sale sale = await verify.Sales.SingleAsync(candidate => candidate.Id == saleId);
        Assert.Null(sale.CostSnapshot);
        Assert.Null((await verify.SaleLines.SingleAsync(candidate => candidate.SaleId == saleId)).CostSnapshot);
        Assert.Equal(7, await QuantityAsync(verify, variantId, s_workshop));
        InventoryMovement movement = await verify.InventoryMovements.SingleAsync(candidate => candidate.RelatedSaleId == saleId);
        Assert.Equal(movement.Id, sale.MovementId);
        Assert.NotNull(movement.ActorId);
        AuditEntry audit = await verify.AuditEntries.SingleAsync(entry => entry.EntityId == saleId);
        Assert.Equal(movement.ActorId, audit.ActorId);
    }

    [Fact]
    public async Task GetSales_OwnerAndUnknownSale_ReturnsTheSaleWithoutAnUnknownCostAndNotFoundAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 2);
        using HttpResponseMessage created = await PostSaleAsync(owner, SaleBody(s_workshop, Line(variantId, 1)));
        Guid saleId = (await ReadJsonAsync(created)).GetProperty("saleId").GetGuid();

        using HttpResponseMessage read = await owner.GetAsync($"{SalesRoute}/{saleId}");
        using HttpResponseMessage unknown = await owner.GetAsync($"{SalesRoute}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        // An unknown cost is omitted, never shown as zero (requirement 9.13).
        Assert.False((await ReadJsonAsync(read)).TryGetProperty("costSnapshot", out _));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task PostSales_RetryWithTheSameKey_ReturnsTheSameSaleAndDeductsOnlyOnceAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        string key = Guid.NewGuid().ToString();
        object body = SaleBody(s_workshop, Line(variantId, 2));

        using HttpResponseMessage first = await PostSaleAsync(staff, body, key);
        using HttpResponseMessage retry = await PostSaleAsync(staff, body, key);
        using HttpResponseMessage changed = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 3)), key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        JsonElement firstBody = await ReadJsonAsync(first);
        JsonElement retryBody = await ReadJsonAsync(retry);
        Assert.Equal(firstBody.GetProperty("saleId").GetGuid(), retryBody.GetProperty("saleId").GetGuid());
        Assert.Equal(firstBody.GetProperty("movementId").GetGuid(), retryBody.GetProperty("movementId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Contains("IdempotencyConflict", await changed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(8, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(1, await verify.SaleLines.CountAsync(line => line.VariantId == variantId));
    }

    [Fact]
    public async Task PostSales_OneLineWithTooLittleStock_RejectsTheWholeSaleAndChangesNothingAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid plenty = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid scarce = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 1);

        using HttpResponseMessage response = await PostSaleAsync(staff, SaleBody(s_workshop, Line(plenty, 4), Line(scarce, 2)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("InsufficientStock", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(10, await QuantityAsync(verify, plenty, s_workshop));
        Assert.Equal(1, await QuantityAsync(verify, scarce, s_workshop));
        Assert.False(await verify.SaleLines.AnyAsync(line => line.VariantId == plenty || line.VariantId == scarce));
        Assert.False(await verify.InventoryMovementLines.AnyAsync(line => line.VariantId == plenty || line.VariantId == scarce));
    }

    [Fact]
    public async Task PostSales_InvalidRequests_AreRefusedWithNothingStoredAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        const string cardNumber = "4111111111111111";

        using HttpResponseMessage noKey = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1)), key: null);
        using HttpResponseMessage noLines = await PostSaleAsync(staff, SaleBody(s_workshop));
        using HttpResponseMessage negativePrice = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1, unitPrice: -1m)));
        using HttpResponseMessage bigDiscount = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1, discount: 10.01m)));
        using HttpResponseMessage zeroQuantity = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 0)));
        using HttpResponseMessage noChannel = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1)) with { Channel = null });
        using HttpResponseMessage noDate = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1)) with { SaleDate = null });
        using HttpResponseMessage noLocation = await PostSaleAsync(staff, SaleBody(null, Line(variantId, 1)));
        using HttpResponseMessage cardDetails = await PostSaleAsync(
            staff,
            SaleBody(s_workshop, Line(variantId, 1)) with { PaymentMethod = cardNumber });

        Assert.All(
            new[] { noKey, noLines, negativePrice, bigDiscount, zeroQuantity, noChannel, noDate, noLocation, cardDetails },
            response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        Assert.DoesNotContain(cardNumber, await cardDetails.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(10, await QuantityAsync(verify, variantId, s_workshop));
        Assert.False(await verify.SaleLines.AnyAsync(line => line.VariantId == variantId));
    }

    [Fact]
    public async Task PostSales_NoPaymentMethod_StoresNoneAndCashIsAcceptedAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);

        using HttpResponseMessage none = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1)) with { PaymentMethod = null });
        using HttpResponseMessage cash = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1)) with { PaymentMethod = "cash" });

        Assert.Equal(HttpStatusCode.Created, none.StatusCode);
        Assert.Equal(HttpStatusCode.Created, cash.StatusCode);
        Assert.False((await ReadJsonAsync(none)).TryGetProperty("paymentMethod", out JsonElement absent) && absent.ValueKind != JsonValueKind.Null);
        Assert.Equal("Cash", (await ReadJsonAsync(cash)).GetProperty("paymentMethod").GetString());
    }

    [Fact]
    public async Task PostSales_SerializedPieceTwice_RejectsTheSecondSaleAsAlreadySoldAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        (Guid variantId, Guid pieceId) = await SeedSerializedPieceAsync();

        using HttpResponseMessage first = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1, pieceId: pieceId)));
        using HttpResponseMessage second = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1, pieceId: pieceId)));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("SerializedPieceUnavailable", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(SaleDisposition.Sold, (await verify.ProductPieces.SingleAsync(piece => piece.Id == pieceId)).SaleDisposition);
        Assert.Equal(1, await verify.SaleLines.CountAsync(line => line.PieceId == pieceId));
    }

    [Fact]
    public async Task PostSales_ConcurrentSalesOfTheLastUnit_AcceptExactlyOneAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 1);

        HttpResponseMessage[] responses = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1)))));

        try
        {
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            Assert.Equal(3, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
            await using PenguinPlankDbContext verify = _factory.CreateContext();
            Assert.Equal(0, await QuantityAsync(verify, variantId, s_workshop));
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
    public async Task PostSales_NamedEvent_SellsFromTheEventLocationAndAClosedEventRefusesAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        Guid eventId = await CreateEventAsync(owner);
        Guid eventLocation = await EventLocationIdAsync(eventId);
        await SeedBalanceAsync(variantId, eventLocation, 5);

        using HttpResponseMessage open = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 2)) with { EventId = eventId });
        await CloseEventAsync(eventId);
        using HttpResponseMessage named = await PostSaleAsync(staff, SaleBody(null, Line(variantId, 1)) with { EventId = eventId });
        using HttpResponseMessage stated = await PostSaleAsync(staff, SaleBody(eventLocation, Line(variantId, 1)));

        Assert.Equal(HttpStatusCode.Created, open.StatusCode);
        JsonElement body = await ReadJsonAsync(open);
        Assert.Equal(eventId, body.GetProperty("eventId").GetGuid());
        Assert.Equal(eventLocation, body.GetProperty("locationId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, named.StatusCode);
        Assert.Contains("EventClosed", await named.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, stated.StatusCode);
        Assert.Contains("EventClosed", await stated.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(10, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(3, await QuantityAsync(verify, variantId, eventLocation));
    }

    [Fact]
    public async Task PostSales_UnknownEvent_ReturnsNotFoundAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 3);

        using HttpResponseMessage response = await PostSaleAsync(staff, SaleBody(null, Line(variantId, 1)) with { EventId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PostSales_ArchivedVariant_IsRefusedAsArchivedAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 3, active: false);

        using HttpResponseMessage response = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("ArchivedRecord", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(3, await QuantityAsync(verify, variantId, s_workshop));
        Assert.False(await verify.SaleLines.AnyAsync(line => line.VariantId == variantId));
    }

    [Fact]
    public async Task PostSales_Anonymous_IsNotAuthorizedAsync()
    {
        using HttpClient anonymous = _factory.CreateClient();

        using HttpResponseMessage post = await anonymous.PostAsJsonAsync(SalesRoute, new { });
        using HttpResponseMessage get = await anonymous.GetAsync($"{SalesRoute}/{Guid.NewGuid()}");

        Assert.True(post.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
    }

    [Fact]
    public async Task PostReturns_Restock_RaisesTheWorkshopBalanceAndShowsStaffNoCostFieldsAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        (Guid saleId, Guid lineId) = await SellAsync(staff, variantId, 4);

        using HttpResponseMessage response = await PostReturnAsync(
            staff,
            saleId,
            ReturnBody(lineId, 3, "Restock", s_workshop, refund: 25.005m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"{SalesRoute}/{saleId}", response.Headers.Location!.OriginalString);
        JsonElement body = await ReadJsonAsync(response);
        Guid returnId = body.GetProperty("returnId").GetGuid();
        Assert.Equal(saleId, body.GetProperty("saleId").GetGuid());
        Assert.Equal(lineId, body.GetProperty("saleLineId").GetGuid());
        Assert.Equal(3, body.GetProperty("quantity").GetInt32());
        Assert.Equal(25.01m, body.GetProperty("refundAmount").GetDecimal());
        Assert.Equal("Restock", body.GetProperty("disposition").GetString());
        Assert.Equal(s_workshop, body.GetProperty("locationId").GetGuid());
        AssertNoCostProperties(body);

        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(9, await QuantityAsync(verify, variantId, s_workshop));
        InventoryMovement movement = await verify.InventoryMovements
            .SingleAsync(candidate => candidate.RelatedSaleId == saleId && candidate.MovementType == "Return");
        Assert.Equal(movement.Id, body.GetProperty("movementId").GetGuid());
        AuditEntry audit = await verify.AuditEntries.SingleAsync(entry => entry.EntityId == returnId);
        Assert.Equal(movement.ActorId, audit.ActorId);
    }

    [Fact]
    public async Task PostReturns_OwnerRestock_AlsoShowsNoCostFieldsAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 2);
        (Guid saleId, Guid lineId) = await SellAsync(owner, variantId, 1);

        using HttpResponseMessage response = await PostReturnAsync(owner, saleId, ReturnBody(lineId, 1, "Restock", s_workshop));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        AssertNoCostProperties(await ReadJsonAsync(response));
    }

    [Fact]
    public async Task PostReturns_Quarantine_RaisesOnlyTheQuarantineBalanceAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        (Guid saleId, Guid lineId) = await SellAsync(staff, variantId, 3);

        using HttpResponseMessage response = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 2, "Quarantine", null));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(PhaseBReferenceData.QuarantineLocationId, (await ReadJsonAsync(response)).GetProperty("locationId").GetGuid());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(7, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(2, await QuantityAsync(verify, variantId, PhaseBReferenceData.QuarantineLocationId));
    }

    [Fact]
    public async Task PostReturns_Scrap_RecordsTheReasonAndRaisesNoBalanceAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        (Guid saleId, Guid lineId) = await SellAsync(staff, variantId, 3);

        using HttpResponseMessage noReason = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 1, "Scrap", null));
        using HttpResponseMessage response = await PostReturnAsync(
            staff,
            saleId,
            ReturnBody(lineId, 1, "Scrap", null, reason: "Warped by moisture"));

        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        JsonElement body = await ReadJsonAsync(response);
        Assert.Equal("Warped by moisture", body.GetProperty("reason").GetString());
        Assert.False(body.TryGetProperty("movementId", out _));
        Assert.False(body.TryGetProperty("locationId", out _));
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(7, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(0, await QuantityAsync(verify, variantId, PhaseBReferenceData.QuarantineLocationId));
        Assert.False(await verify.InventoryMovements.AnyAsync(movement => movement.RelatedSaleId == saleId && movement.MovementType == "Return"));
    }

    [Fact]
    public async Task PostReturns_CumulativeReturnsAboveTheSoldQuantity_AreRefusedAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        (Guid saleId, Guid lineId) = await SellAsync(staff, variantId, 3);

        using HttpResponseMessage first = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 2, "Restock", s_workshop));
        using HttpResponseMessage tooMany = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 2, "Restock", s_workshop));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Contains("ReturnExceedsSoldQuantity", await tooMany.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(9, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(1, await verify.SaleReturnLines.CountAsync(line => line.OriginalSaleLineId == lineId));
    }

    [Fact]
    public async Task PostReturns_RetryWithTheSameKey_ReturnsTheSameReturnAndRestocksOnlyOnceAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        (Guid saleId, Guid lineId) = await SellAsync(staff, variantId, 4);
        string key = Guid.NewGuid().ToString();
        object body = ReturnBody(lineId, 2, "Restock", s_workshop);

        using HttpResponseMessage first = await PostReturnAsync(staff, saleId, body, key);
        using HttpResponseMessage retry = await PostReturnAsync(staff, saleId, body, key);
        using HttpResponseMessage changed = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 3, "Restock", s_workshop), key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        JsonElement firstBody = await ReadJsonAsync(first);
        JsonElement retryBody = await ReadJsonAsync(retry);
        Assert.Equal(firstBody.GetProperty("returnId").GetGuid(), retryBody.GetProperty("returnId").GetGuid());
        Assert.Equal(firstBody.GetProperty("movementId").GetGuid(), retryBody.GetProperty("movementId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Contains("IdempotencyConflict", await changed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(8, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(1, await verify.SaleReturnLines.CountAsync(line => line.OriginalSaleLineId == lineId));
    }

    [Fact]
    public async Task PostReturns_RestockedSerializedPiece_CanBeSoldAgainAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        (Guid variantId, Guid pieceId) = await SeedSerializedPieceAsync();
        using HttpResponseMessage sold = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1, pieceId: pieceId)));
        JsonElement sale = await ReadJsonAsync(sold);
        Guid saleId = sale.GetProperty("saleId").GetGuid();
        Guid lineId = sale.GetProperty("lines")[0].GetProperty("saleLineId").GetGuid();

        using HttpResponseMessage returned = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 1, "Restock", s_workshop));
        using HttpResponseMessage resale = await PostSaleAsync(staff, SaleBody(s_workshop, Line(variantId, 1, pieceId: pieceId)));

        Assert.Equal(HttpStatusCode.Created, returned.StatusCode);
        Assert.Equal(HttpStatusCode.Created, resale.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(SaleDisposition.Sold, (await verify.ProductPieces.SingleAsync(piece => piece.Id == pieceId)).SaleDisposition);
        Assert.Equal(2, await verify.SaleLines.CountAsync(line => line.PieceId == pieceId));
    }

    [Fact]
    public async Task PostReturns_InvalidRequests_AreRefusedWithNothingStoredAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        (Guid saleId, Guid lineId) = await SellAsync(staff, variantId, 3);

        using HttpResponseMessage noKey = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 1, "Restock", s_workshop), key: null);
        using HttpResponseMessage noLine = await PostReturnAsync(staff, saleId, ReturnBody(null, 1, "Restock", s_workshop));
        using HttpResponseMessage zero = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 0, "Restock", s_workshop));
        using HttpResponseMessage noDisposition = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 1, null, s_workshop));
        using HttpResponseMessage badDisposition = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 1, "Discard", s_workshop));
        using HttpResponseMessage noLocation = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 1, "Restock", null));
        using HttpResponseMessage noRefund = await PostReturnAsync(staff, saleId, ReturnBody(lineId, 1, "Restock", s_workshop, refund: null));
        using HttpResponseMessage toQuarantine = await PostReturnAsync(
            staff,
            saleId,
            ReturnBody(lineId, 1, "Restock", PhaseBReferenceData.QuarantineLocationId));

        Assert.All(
            new[] { noKey, noLine, zero, noDisposition, badDisposition, noLocation, noRefund, toQuarantine },
            response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(7, await QuantityAsync(verify, variantId, s_workshop));
        Assert.False(await verify.SaleReturnLines.AnyAsync(line => line.OriginalSaleLineId == lineId));
    }

    [Fact]
    public async Task PostReturns_UnknownSaleOrLine_ReturnsNotFoundAndAnonymousIsNotAuthorizedAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        using HttpClient anonymous = _factory.CreateClient();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 3);
        (Guid saleId, Guid lineId) = await SellAsync(staff, variantId, 1);

        using HttpResponseMessage unknownSale = await PostReturnAsync(staff, Guid.NewGuid(), ReturnBody(lineId, 1, "Restock", s_workshop));
        using HttpResponseMessage unknownLine = await PostReturnAsync(staff, saleId, ReturnBody(Guid.NewGuid(), 1, "Restock", s_workshop));
        using HttpResponseMessage unauthenticated = await anonymous.PostAsJsonAsync($"{SalesRoute}/{saleId}/returns", new { });

        Assert.Equal(HttpStatusCode.NotFound, unknownSale.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownLine.StatusCode);
        Assert.True(unauthenticated.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task PostReversal_OwnerAfterAPartialReturn_PutsBackOnlyTheUnreturnedQuantityAndLinksTheReversalAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        (Guid saleId, Guid lineId) = await SellAsync(owner, variantId, 4);
        using HttpResponseMessage returned = await PostReturnAsync(owner, saleId, ReturnBody(lineId, 1, "Restock", s_workshop));
        Assert.Equal(HttpStatusCode.Created, returned.StatusCode);

        using HttpResponseMessage response = await PostReversalAsync(owner, saleId, new { reason = "Entered twice" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        JsonElement body = await ReadJsonAsync(response);
        Guid reversalId = body.GetProperty("reversalId").GetGuid();
        Assert.Equal($"{SalesRoute}/{reversalId}", response.Headers.Location!.OriginalString);
        Assert.Equal(saleId, body.GetProperty("saleId").GetGuid());
        Assert.Equal(-30m, body.GetProperty("amount").GetDecimal());
        Assert.Equal(s_workshop, body.GetProperty("locationId").GetGuid());
        Assert.Equal("Entered twice", body.GetProperty("reason").GetString());
        JsonElement line = Assert.Single(body.GetProperty("lines").EnumerateArray());
        Assert.Equal((variantId, 3), (line.GetProperty("variantId").GetGuid(), line.GetProperty("quantity").GetInt32()));
        AssertNoCostProperties(body);

        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(10, await QuantityAsync(verify, variantId, s_workshop));
        Sale reversal = await verify.Sales.SingleAsync(candidate => candidate.ReversalOfSaleId == saleId);
        Assert.Equal(reversalId, reversal.Id);
        Assert.Equal(reversal.MovementId, body.GetProperty("movementId").GetGuid());
        Assert.True(await verify.AuditEntries.AnyAsync(entry => entry.EntityId == reversalId));
        Assert.Equal(4, (await verify.SaleLines.SingleAsync(candidate => candidate.Id == lineId)).Quantity);

        using HttpResponseMessage read = await owner.GetAsync($"{SalesRoute}/{reversalId}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Fact]
    public async Task PostReversal_Staff_IsForbiddenAndChangesNothingAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        (Guid saleId, _) = await SellAsync(staff, variantId, 3);

        using HttpResponseMessage response = await PostReversalAsync(staff, saleId, null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(7, await QuantityAsync(verify, variantId, s_workshop));
        Assert.False(await verify.Sales.AnyAsync(candidate => candidate.ReversalOfSaleId == saleId));
    }

    [Fact]
    public async Task PostReversal_SecondReversalWithANewKey_ReturnsConflictAndAddsNothingAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        (Guid saleId, Guid lineId) = await SellAsync(owner, variantId, 3);

        using HttpResponseMessage first = await PostReversalAsync(owner, saleId, null);
        using HttpResponseMessage second = await PostReversalAsync(owner, saleId, null);
        using HttpResponseMessage lateReturn = await PostReturnAsync(owner, saleId, ReturnBody(lineId, 1, "Restock", s_workshop));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, lateReturn.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(10, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(1, await verify.Sales.CountAsync(candidate => candidate.ReversalOfSaleId == saleId));
    }

    [Fact]
    public async Task PostReversal_RetryWithTheSameKey_ReturnsTheSameReversalAndPutsStockBackOnlyOnceAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 10);
        (Guid saleId, _) = await SellAsync(owner, variantId, 3);
        string key = Guid.NewGuid().ToString();

        using HttpResponseMessage first = await PostReversalAsync(owner, saleId, null, key);
        using HttpResponseMessage retry = await PostReversalAsync(owner, saleId, null, key);
        using HttpResponseMessage changed = await PostReversalAsync(owner, saleId, new { reason = "different" }, key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal(
            (await ReadJsonAsync(first)).GetProperty("reversalId").GetGuid(),
            (await ReadJsonAsync(retry)).GetProperty("reversalId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(10, await QuantityAsync(verify, variantId, s_workshop));
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.MovementType == "Return" && movement.RelatedSaleId == saleId));
    }

    [Fact]
    public async Task PostReversal_SerializedPiece_CanBeSoldAgainAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid variantId, Guid pieceId) = await SeedSerializedPieceAsync();
        using HttpResponseMessage sold = await PostSaleAsync(owner, SaleBody(s_workshop, Line(variantId, 1, pieceId: pieceId)));
        Guid saleId = (await ReadJsonAsync(sold)).GetProperty("saleId").GetGuid();

        using HttpResponseMessage reversed = await PostReversalAsync(owner, saleId, null);
        using HttpResponseMessage resale = await PostSaleAsync(owner, SaleBody(s_workshop, Line(variantId, 1, pieceId: pieceId)));

        Assert.Equal(HttpStatusCode.Created, reversed.StatusCode);
        Assert.Equal(HttpStatusCode.Created, resale.StatusCode);
    }

    [Fact]
    public async Task PostReversal_MissingKeyUnknownSaleOrTooLongReason_IsRefusedAndAnonymousIsNotAuthorizedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpClient anonymous = _factory.CreateClient();
        Guid variantId = await SeedVariantAsync(TrackingMode.Quantity, workshopQuantity: 3);
        (Guid saleId, _) = await SellAsync(owner, variantId, 1);

        using HttpResponseMessage noKey = await PostReversalAsync(owner, saleId, null, key: null);
        using HttpResponseMessage unknown = await PostReversalAsync(owner, Guid.NewGuid(), null);
        using HttpResponseMessage longReason = await PostReversalAsync(owner, saleId, new { reason = new string('r', 1001) });
        using HttpResponseMessage unauthenticated = await anonymous.PostAsJsonAsync($"{SalesRoute}/{saleId}/reversal", new { });

        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, longReason.StatusCode);
        Assert.True(unauthenticated.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.Sales.AnyAsync(candidate => candidate.ReversalOfSaleId == saleId));
    }

    private static async Task<HttpResponseMessage> PostReversalAsync(HttpClient client, Guid saleId, object? body, string? key = "")
    {
        using HttpRequestMessage request = new(HttpMethod.Post, $"{SalesRoute}/{saleId}/reversal");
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

    private static void AssertNoCostProperties(JsonElement element)
    {
        foreach (string name in new[] { "costSnapshot", "cost", "margin", "profit" })
        {
            Assert.False(element.TryGetProperty(name, out _), $"The return response must not carry '{name}'.");
        }
    }

    private sealed record ReturnBodyDto
    {
        public Guid? SaleLineId { get; init; }

        public int? Quantity { get; init; }

        public decimal? RefundAmount { get; init; } = 10m;

        public string? Disposition { get; init; }

        public Guid? LocationId { get; init; }

        public string? Reason { get; init; }
    }

    private static ReturnBodyDto ReturnBody(
        Guid? saleLineId,
        int quantity,
        string? disposition,
        Guid? locationId,
        decimal? refund = 10m,
        string? reason = null) =>
        new()
        {
            SaleLineId = saleLineId,
            Quantity = quantity,
            RefundAmount = refund,
            Disposition = disposition,
            LocationId = locationId,
            Reason = reason,
        };

    private static async Task<HttpResponseMessage> PostReturnAsync(HttpClient client, Guid saleId, object body, string? key = "")
    {
        using HttpRequestMessage request = new(HttpMethod.Post, $"{SalesRoute}/{saleId}/returns") { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        string? resolved = key is null ? null : key.Length == 0 ? Guid.NewGuid().ToString() : key;
        if (resolved is not null)
        {
            request.Headers.Add("Idempotency-Key", resolved);
        }

        return await client.SendAsync(request);
    }

    private static async Task<(Guid SaleId, Guid SaleLineId)> SellAsync(HttpClient client, Guid variantId, int quantity)
    {
        using HttpResponseMessage response = await PostSaleAsync(client, SaleBody(s_workshop, Line(variantId, quantity)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        JsonElement sale = await ReadJsonAsync(response);
        return (sale.GetProperty("saleId").GetGuid(), sale.GetProperty("lines")[0].GetProperty("saleLineId").GetGuid());
    }

    private static void AssertNoCostFields(JsonElement sale)
    {
        string[] excluded = ["costSnapshot", "cost", "margin", "profit"];
        foreach (string name in excluded)
        {
            Assert.False(sale.TryGetProperty(name, out _), $"The sale response must not carry '{name}'.");
        }

        foreach (JsonElement line in sale.GetProperty("lines").EnumerateArray())
        {
            foreach (string name in excluded)
            {
                Assert.False(line.TryGetProperty(name, out _), $"A sale line must not carry '{name}'.");
            }
        }
    }

    private sealed record SaleBodyDto
    {
        public DateOnly? SaleDate { get; init; } = new DateOnly(2031, 6, 7);

        public string? Channel { get; init; } = "Market";

        public Guid? EventId { get; init; }

        public Guid? LocationId { get; init; }

        public string? PaymentMethod { get; init; } = "Card";

        public IReadOnlyList<object> Lines { get; init; } = [];
    }

    private static SaleBodyDto SaleBody(Guid? locationId, params object[] lines) =>
        new() { LocationId = locationId, Lines = lines };

    private static object Line(
        Guid variantId,
        int quantity,
        Guid? pieceId = null,
        decimal unitPrice = 10m,
        decimal discount = 0m,
        decimal tax = 0m) =>
        new { variantId, pieceId, quantity, unitPrice, lineDiscount = discount, tax };

    private static async Task<HttpResponseMessage> PostSaleAsync(HttpClient client, object body, string? key = "")
    {
        using HttpRequestMessage request = new(HttpMethod.Post, SalesRoute) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        string? resolved = key is null ? null : key.Length == 0 ? Guid.NewGuid().ToString() : key;
        if (resolved is not null)
        {
            request.Headers.Add("Idempotency-Key", resolved);
        }

        return await client.SendAsync(request);
    }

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
            name = $"Sales market {Guid.NewGuid():N}",
            venue = "Pier 39",
            timezone = "America/Los_Angeles",
            start = $"{date}T09:00:00",
            end = $"{date}T17:00:00",
        };
        using HttpRequestMessage request = new(HttpMethod.Post, EventRoute) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(owner));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using HttpResponseMessage response = await owner.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> EventLocationIdAsync(Guid eventId)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        return await context.Locations
            .Where(location => location.Type == LocationType.Event && location.EventId == eventId)
            .Select(location => location.Id)
            .SingleAsync();
    }

    private async Task CloseEventAsync(Guid eventId)
    {
        // Closing runs through the reconciliation command, which a later task adds, so the status is set directly.
        await using PenguinPlankDbContext context = _factory.CreateContext();
        await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Events] SET [Status] = 'Closed' WHERE [Id] = {eventId}");
    }

    private static async Task<int> QuantityAsync(PenguinPlankDbContext context, Guid variantId, Guid locationId) =>
        await context.InventoryBalances
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();

    private async Task<Guid> SeedVariantAsync(TrackingMode trackingMode, int workshopQuantity, bool active = true)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        ProductVariant variant = NewVariant(context, trackingMode, active);
        context.InventoryBalances.Add(NewBalance(variant.Id, s_workshop, workshopQuantity));
        await context.SaveChangesAsync();
        return variant.Id;
    }

    private async Task SeedBalanceAsync(Guid variantId, Guid locationId, int quantity)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        context.InventoryBalances.Add(NewBalance(variantId, locationId, quantity));
        await context.SaveChangesAsync();
    }

    private async Task<(Guid VariantId, Guid PieceId)> SeedSerializedPieceAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        ProductVariant variant = NewVariant(context, TrackingMode.Serialized, active: true);
        context.InventoryBalances.Add(NewBalance(variant.Id, s_workshop, 1));
        var piece = new ProductPiece
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            ActiveFlag = true,
            CurrentLocationId = s_workshop,
            SaleDisposition = SaleDisposition.None,
        };
        context.ProductPieces.Add(piece);
        await context.SaveChangesAsync();
        return (variant.Id, piece.Id);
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

    private static InventoryBalance NewBalance(Guid variantId, Guid locationId, int quantity) =>
        new()
        {
            Id = Guid.NewGuid(),
            VariantId = variantId,
            LocationId = locationId,
            Quantity = quantity,
        };

    private Task<HttpClient> NewStaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);
}
