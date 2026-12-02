using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using IntegrationTests.Support;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Acceptance;

/// <summary>
/// The Phase B ledger replay verification (task 17.1; requirements 18.11 and 1.9). After a scenario that
/// exercises every stock-changing command family through the real API, the signed sum of the append-only
/// ledger lines must equal the <c>InventoryBalance</c> projection for every variant and Location.
/// </summary>
/// <remarks>
/// The test owns a dedicated database, separate from the shared acceptance database, because several
/// other suites arrange balances directly without ledger lines and would make a whole-database replay
/// meaningless. The replay is computed in SQL by <see cref="LedgerReconciliation"/>, independently of the
/// application write paths.
/// </remarks>
public sealed class LedgerReplayVerificationTests
{
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;
    private static readonly Guid s_quarantine = PhaseBReferenceData.QuarantineLocationId;

    [Fact]
    public async Task LedgerReplay_AfterAllStockCommandFamilies_EqualsEveryBalanceAsync()
    {
        // Arrange: an isolated, migrated database, an Owner session and three quantity variants.
        AcceptanceApiFactory factory = new();
        try
        {
            await factory.InitializeAsync();
            using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
            Guid[] variants = await SeedVariantsAsync(factory, count: 3);

            // Act: receipts, transfers, damage, donation, correction, sales, a return and a reversal.
            foreach (Guid variantId in variants)
            {
                await PostCreatedAsync(owner, "/api/v1/inventory/receipts", new
                {
                    locationId = s_workshop,
                    lines = new[] { new { variantId, quantity = 40 } },
                });
            }

            await PostCreatedAsync(owner, "/api/v1/inventory/transfers", new
            {
                sourceLocationId = s_workshop,
                destinationLocationId = s_quarantine,
                lines = new[] { new { variantId = variants[0], quantity = 7 }, new { variantId = variants[1], quantity = 3 } },
            });
            await PostCreatedAsync(owner, "/api/v1/inventory/damage", new
            {
                movementType = "Damage",
                sourceLocationId = s_workshop,
                lines = new[] { new { variantId = variants[1], quantity = 2 } },
            });
            await PostCreatedAsync(owner, "/api/v1/inventory/donations", new
            {
                movementType = "Donation",
                sourceLocationId = s_workshop,
                lines = new[] { new { variantId = variants[2], quantity = 4 } },
            });
            await PostCreatedAsync(owner, "/api/v1/inventory/adjustments", new
            {
                locationId = s_workshop,
                variantId = variants[2],
                signedQuantity = -3,
                reason = "Recount",
            });

            JsonElement kept = await PostCreatedAsync(owner, "/api/v1/sales", SaleBody(variants[0], 5));
            Guid keptSaleId = kept.GetProperty("saleId").GetGuid();
            Guid keptLineId = kept.GetProperty("lines")[0].GetProperty("saleLineId").GetGuid();
            await PostCreatedAsync(owner, $"/api/v1/sales/{keptSaleId}/returns", new
            {
                saleLineId = keptLineId,
                quantity = 2,
                refundAmount = 20m,
                disposition = "Restock",
                locationId = s_workshop,
            });
            await PostCreatedAsync(owner, $"/api/v1/sales/{keptSaleId}/returns", new
            {
                saleLineId = keptLineId,
                quantity = 1,
                refundAmount = 10m,
                disposition = "Quarantine",
            });

            JsonElement reversed = await PostCreatedAsync(owner, "/api/v1/sales", SaleBody(variants[1], 6));
            await PostCreatedAsync(owner, $"/api/v1/sales/{reversed.GetProperty("saleId").GetGuid()}/reversal", new
            {
                reason = "Entered twice",
            });

            // Assert: the ledger is not empty and every variant and Location reconciles.
            Assert.True(await LedgerReconciliation.CountLedgerLinesAsync(factory.ConnectionString, CancellationToken.None) > 0);
            IReadOnlyList<LedgerMismatch> mismatches =
                await LedgerReconciliation.FindMismatchesAsync(factory.ConnectionString, CancellationToken.None);
            Assert.True(
                mismatches.Count == 0,
                "Balances differ from the replayed ledger: " + string.Join("; ", mismatches));
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task FindMismatchesAsync_BalanceChangedOutsideTheLedger_ReportsTheDifferenceAsync()
    {
        AcceptanceApiFactory factory = new();
        try
        {
            await factory.InitializeAsync();
            using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
            Guid variantId = (await SeedVariantsAsync(factory, count: 1))[0];
            await PostCreatedAsync(owner, "/api/v1/inventory/receipts", new
            {
                locationId = s_workshop,
                lines = new[] { new { variantId, quantity = 5 } },
            });

            await using (PenguinPlankDbContext context = factory.CreateContext())
            {
                InventoryBalance balance = context.InventoryBalances.Single(row => row.VariantId == variantId);
                balance.Quantity += 1;
                await context.SaveChangesAsync();
            }

            IReadOnlyList<LedgerMismatch> mismatches =
                await LedgerReconciliation.FindMismatchesAsync(factory.ConnectionString, CancellationToken.None);

            LedgerMismatch mismatch = Assert.Single(mismatches);
            Assert.Equal(variantId, mismatch.VariantId);
            Assert.Equal(6, mismatch.BalanceQuantity);
            Assert.Equal(5, mismatch.ReplayedQuantity);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    private static object SaleBody(Guid variantId, int quantity) => new
    {
        saleDate = "2031-06-07",
        channel = "Market",
        paymentMethod = "Card",
        locationId = s_workshop,
        lines = new[]
        {
            new { variantId, pieceId = (Guid?)null, quantity, unitPrice = 10m, lineDiscount = 0m, tax = 0m },
        },
    };

    private static async Task<JsonElement> PostCreatedAsync(HttpClient client, string uri, object body)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, uri) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using HttpResponseMessage response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"POST {uri} returned {(int)response.StatusCode}: {text}");
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static async Task<Guid[]> SeedVariantsAsync(AcceptanceApiFactory factory, int count)
    {
        await using PenguinPlankDbContext context = factory.CreateContext();
        Product product = new()
        {
            Id = Guid.NewGuid(),
            Name = "Ledger replay board",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };
        context.Products.Add(product);
        List<Guid> ids = [];
        for (int index = 0; index < count; index++)
        {
            ProductVariant variant = new()
            {
                Id = Guid.NewGuid(),
                ProductId = product.Id,
                Sku = $"LEDGER-{Guid.NewGuid():N}",
                TrackingMode = TrackingMode.Quantity,
                UnitOfMeasure = "each",
                ActiveFlag = true,
            };
            context.ProductVariants.Add(variant);
            ids.Add(variant.Id);
        }

        await context.SaveChangesAsync();
        return [.. ids];
    }
}
