using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Fulfillment;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
namespace IntegrationTests.Persistence;

/// <summary>
/// Linked Shopify orders are read through the one Shopify connection the workshop is linked to, with that connection's
/// variant links and the raw (possibly oversold) counts at the workshop's Shopify location.
/// </summary>
public sealed class ShopifyCommitmentContextStoreIntegrationTests(SqlServerDatabaseFixture fixture) : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;

    // The one test in this class, so it owns the workshop's Shopify mappings in its database.
    [Fact]
    public async Task LoadAsync_LinkedOrders_UseTheWorkshopConnectionItsLinksAndRawCountsAsync()
    {
        Guid connectionId = Guid.NewGuid();
        string account = $"{Guid.NewGuid():N}.myshopify.com";
        string workshopGid = $"gid://shopify/Location/{Guid.NewGuid():N}";
        string otherGid = $"gid://shopify/Location/{Guid.NewGuid():N}";
        DateTimeOffset syncedAt = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        Guid board = Guid.NewGuid();
        Guid oversold = Guid.NewGuid();
        Guid linkedOrder = Guid.NewGuid();
        Guid unlinkedOrder = Guid.NewGuid();
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = account, ApiVersion = "2025-01" });
            Guid productId = Guid.NewGuid();
            context.Products.Add(new Product { Id = productId, Name = "Commitment test" });
            foreach (Guid id in new[] { board, oversold })
            {
                context.ProductVariants.Add(new ProductVariant { Id = id, ProductId = productId, Sku = $"CM-{id:N}", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each" });
                context.ShopifyVariantLinks.Add(new ShopifyVariantLink
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = connectionId,
                    VariantId = id,
                    ShopifyVariantId = $"gid://shopify/ProductVariant/{id:N}",
                    ShopifyInventoryItemId = $"gid://shopify/InventoryItem/{id:N}",
                });
            }

            foreach ((Guid id, string gid, int available) in new[] { (board, workshopGid, 2), (board, otherGid, 9), (oversold, workshopGid, -1) })
            {
                context.ShopifyInventorySnapshots.Add(new ShopifyInventorySnapshot
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = connectionId,
                    ShopifyInventoryItemId = $"gid://shopify/InventoryItem/{id:N}",
                    ShopifyLocationId = gid,
                    LocationName = "Starflower",
                    Available = available,
                    Committed = id == board ? 1 : null,
                    OnHand = id == board ? available + 1 : null,
                    SyncedAtUtc = syncedAt,
                });
            }

            context.FaireOrders.Add(new FaireOrder { Id = linkedOrder, OrderNumber = "HEY5K394NB", OrderDate = new DateOnly(2026, 12, 2), ShipDate = new DateOnly(2026, 12, 10), ShopifyOrderReference = " #HEY5K394NB " });
            context.FaireOrders.Add(new FaireOrder { Id = unlinkedOrder, OrderNumber = "KM69TASYXZ", OrderDate = new DateOnly(2026, 12, 2), ShipDate = new DateOnly(2026, 12, 10) });
            await context.SaveChangesAsync();
        }

        // Before the workshop is linked to a Shopify location there is no store to read.
        await using (PenguinPlankDbContext reading = fixture.CreateContext())
        {
            ShopifyCommitmentContext unlinked = await new EfShopifyCommitmentContextStore(reading, new UsableCredentials())
                .LoadAsync([linkedOrder, unlinkedOrder], CancellationToken.None);
            Assert.Null(unlinked.Store);
            Assert.Contains("workshop's Shopify location", unlinked.StoreProblem, StringComparison.Ordinal);
            Assert.Equal([new LinkedFaireOrder(linkedOrder, "#HEY5K394NB", new DateOnly(2026, 12, 10), "HEY5K394NB")], unlinked.Orders);
        }

        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.EntityMappings.Add(Mapping(connectionId, account, workshopGid));
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext reading = fixture.CreateContext())
        {
            ShopifyCommitmentContext loaded = await new EfShopifyCommitmentContextStore(reading, new UsableCredentials())
                .LoadAsync([linkedOrder, unlinkedOrder], CancellationToken.None);
            Assert.NotNull(loaded.Store);
            Assert.Equal((account, "2025-01", "shopify-main"), (loaded.Store.Account, loaded.Store.ApiVersion, loaded.Store.CredentialReference));
            Assert.Equal(board, loaded.VariantsByShopifyId[$"gid://shopify/ProductVariant/{board:N}"]);
            Assert.Equal(new WorkshopVariantCount(2, syncedAt, 1, 3), loaded.WorkshopCounts[board]);
            Assert.Null(loaded.WorkshopCounts[oversold].Committed);
            Assert.Equal(-1, loaded.WorkshopCounts[oversold].Available);
        }

        Guid secondConnection = Guid.NewGuid();
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            string secondAccount = $"{Guid.NewGuid():N}.myshopify.com";
            context.IntegrationConnections.Add(new IntegrationConnection { Id = secondConnection, Platform = "Shopify", Account = secondAccount, ApiVersion = "2025-01" });
            context.EntityMappings.Add(Mapping(secondConnection, secondAccount, $"gid://shopify/Location/{Guid.NewGuid():N}"));
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext final = fixture.CreateContext();
        ShopifyCommitmentContext ambiguous = await new EfShopifyCommitmentContextStore(final, new UsableCredentials())
            .LoadAsync([linkedOrder], CancellationToken.None);
        Assert.Null(ambiguous.Store);
        Assert.Contains("more than one Shopify connection", ambiguous.StoreProblem, StringComparison.Ordinal);
    }

    private static EntityMapping Mapping(Guid connectionId, string account, string shopifyLocationId) => new()
    {
        Id = Guid.NewGuid(),
        ConnectionId = connectionId,
        Platform = "Shopify",
        Account = account,
        ExternalId = shopifyLocationId,
        OwnerType = "Location",
        InternalId = s_workshop,
    };

    private sealed class UsableCredentials : ICredentialStore
    {
        public Task<Result> StashReferenceAsync(Guid connectionId, CredentialReference reference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<CredentialResolution>> ResolveAsync(Guid connectionId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new CredentialResolution(CredentialUseDecision.Usable, CredentialReference.Create("shopify-main").Value)));

        public Task<Result> RecordCredentialStateAsync(Guid connectionId, CredentialState state, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
