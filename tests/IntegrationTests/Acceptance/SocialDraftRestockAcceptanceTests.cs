using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
using static IntegrationTests.Acceptance.SocialDraftApiHarness;
using static IntegrationTests.Marketing.SocialSeed;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Restock wording follows fresh sellable stock, read through the real API from real Shopify sync snapshots, workshop
/// balances and allocations: "back in stock" only when Shopify's fresh count and the workshop's unallocated count are both
/// above zero. Anything else is a spotlight with a warning that names why.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class SocialDraftRestockAcceptanceTests(AcceptanceApiFactory factory)
{
    private static readonly string[] s_forbiddenInSpotlight = ["back in stock", "restocked", "available now"];
    private readonly SocialDraftApiHarness _harness = new(factory);

    [Fact]
    public async Task Restock_FreshSellableStock_UsesBackInStockWordingWithTheStorefrontLinkAsync()
    {
        Seeded seeded = await SeedAsync("fresh", shopifyAvailable: 5, syncAge: TimeSpan.FromHours(1), workshopQuantity: 5, allocated: 0, storefrontUrl: "https://shop.example/products/board");
        try
        {
            using HttpClient owner = await _harness.OwnerAsync();

            JsonElement preview = await PreviewAsync(owner, seeded);

            Assert.Equal("Available", preview.GetProperty("availability").GetString());
            Assert.Empty(preview.GetProperty("warnings").EnumerateArray());
            string facebook = preview.GetProperty("facebookCaption").GetString()!;
            string instagram = preview.GetProperty("instagramCaption").GetString()!;
            Assert.Contains($"Back in stock: {seeded.ProductName}", facebook, StringComparison.Ordinal);
            Assert.Contains("https://shop.example/products/board", facebook, StringComparison.Ordinal);
            Assert.Contains("Back in stock", instagram, StringComparison.Ordinal);
            Assert.DoesNotContain("https://", instagram, StringComparison.Ordinal);
            await AssertCreatedDraftMatchesAsync(owner, seeded, facebook, instagram);
        }
        finally
        {
            await UnlinkWorkshopAsync(seeded);
        }
    }

    [Fact]
    public async Task Restock_ShopifyCountIsLowerThanTheWorkshopCount_StillAvailableAsync()
    {
        Seeded seeded = await SeedAsync("lower", shopifyAvailable: 2, syncAge: TimeSpan.FromHours(2), workshopQuantity: 8, allocated: 0);
        try
        {
            using HttpClient owner = await _harness.OwnerAsync();

            JsonElement preview = await PreviewAsync(owner, seeded);

            Assert.Equal("Available", preview.GetProperty("availability").GetString());
            Assert.Contains("Back in stock", preview.GetProperty("facebookCaption").GetString()!, StringComparison.Ordinal);
        }
        finally
        {
            await UnlinkWorkshopAsync(seeded);
        }
    }

    [Fact]
    public async Task Restock_ShopifyHasCommittedEverything_IsOutOfStockAndUsesSpotlightWordingAsync()
    {
        Seeded seeded = await SeedAsync("committed", shopifyAvailable: 0, syncAge: TimeSpan.FromHours(1), workshopQuantity: 6, allocated: 0);
        try
        {
            await AssertSpotlightAsync(seeded, "OutOfStock", "out of stock");
        }
        finally
        {
            await UnlinkWorkshopAsync(seeded);
        }
    }

    [Fact]
    public async Task Restock_WorkshopStockIsAllAllocated_IsOutOfStockAndUsesSpotlightWordingAsync()
    {
        Seeded seeded = await SeedAsync("allocated", shopifyAvailable: 6, syncAge: TimeSpan.FromHours(1), workshopQuantity: 3, allocated: 3);
        try
        {
            await AssertSpotlightAsync(seeded, "OutOfStock", "out of stock");
        }
        finally
        {
            await UnlinkWorkshopAsync(seeded);
        }
    }

    [Fact]
    public async Task Restock_ShopifySyncIsOlderThanTheFreshnessLimit_IsStaleAndUsesSpotlightWordingAsync()
    {
        Seeded seeded = await SeedAsync("stale", shopifyAvailable: 9, syncAge: TimeSpan.FromDays(3), workshopQuantity: 9, allocated: 0);
        try
        {
            await AssertSpotlightAsync(seeded, "Stale", "out of date");
        }
        finally
        {
            await UnlinkWorkshopAsync(seeded);
        }
    }

    [Fact]
    public async Task Restock_VariantNotLinkedToShopify_IsUnknownAndUsesSpotlightWordingAsync()
    {
        Seeded seeded = await SeedAsync("unknown", shopifyAvailable: null, syncAge: TimeSpan.Zero, workshopQuantity: 9, allocated: 0);
        try
        {
            await AssertSpotlightAsync(seeded, "Unknown", "unknown");
        }
        finally
        {
            await UnlinkWorkshopAsync(seeded);
        }
    }

    [Fact]
    public async Task Restock_ChosenVariantFromAnotherProduct_IsRejectedAsync()
    {
        Seeded first = await SeedAsync("mine", shopifyAvailable: 5, syncAge: TimeSpan.FromHours(1), workshopQuantity: 5, allocated: 0);
        Seeded other = await SeedAsync("theirs", shopifyAvailable: 5, syncAge: TimeSpan.FromHours(1), workshopQuantity: 5, allocated: 0);
        try
        {
            using HttpClient owner = await _harness.OwnerAsync();

            using HttpResponseMessage preview = await owner.GetAsync(
                $"{Route}/preview?sourceType=Product&sourceId={first.ProductId}&variantId={other.VariantId}&template=ProductRestock");
            using HttpResponseMessage noVariant = await owner.GetAsync(
                $"{Route}/preview?sourceType=Product&sourceId={first.ProductId}&template=ProductRestock");

            Assert.Equal(HttpStatusCode.BadRequest, preview.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, noVariant.StatusCode);
        }
        finally
        {
            await UnlinkWorkshopAsync(first);
            await UnlinkWorkshopAsync(other);
        }
    }

    private async Task AssertSpotlightAsync(Seeded seeded, string state, string described)
    {
        using HttpClient owner = await _harness.OwnerAsync();

        JsonElement preview = await PreviewAsync(owner, seeded);

        Assert.Equal(state, preview.GetProperty("availability").GetString());
        string facebook = preview.GetProperty("facebookCaption").GetString()!;
        string instagram = preview.GetProperty("instagramCaption").GetString()!;
        foreach (string caption in new[] { facebook, instagram })
        {
            Assert.Contains("Spotlight", caption, StringComparison.Ordinal);
            foreach (string phrase in s_forbiddenInSpotlight)
            {
                Assert.DoesNotContain(phrase, caption, StringComparison.OrdinalIgnoreCase);
            }
        }

        JsonElement warning = Assert.Single(preview.GetProperty("warnings").EnumerateArray());
        Assert.Equal("SpotlightWording", warning.GetProperty("code").GetString());
        Assert.Contains(described, warning.GetProperty("message").GetString()!, StringComparison.Ordinal);
        await AssertCreatedDraftMatchesAsync(owner, seeded, facebook, instagram);
    }

    // The saved draft holds exactly the captions the Owner saw before creating it, and a later read does not rewrite them.
    private static async Task AssertCreatedDraftMatchesAsync(HttpClient owner, Seeded seeded, string facebook, string instagram)
    {
        using HttpResponseMessage created = await SendJsonAsync(
            owner,
            HttpMethod.Post,
            Route,
            new { sourceType = "Product", sourceId = seeded.ProductId, variantId = seeded.VariantId, template = "ProductRestock" },
            idempotencyKey: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Guid draftId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();

        (JsonElement draft, _) = await GetDraftAsync(owner, draftId);

        Assert.Equal(facebook, draft.GetProperty("facebook").GetProperty("caption").GetString());
        Assert.Equal(instagram, draft.GetProperty("instagram").GetProperty("caption").GetString());
        Assert.Equal(seeded.VariantId, draft.GetProperty("variantId").GetGuid());
        Assert.Equal(seeded.ProductName, draft.GetProperty("sourceLabel").GetString());
    }

    private static async Task<JsonElement> PreviewAsync(HttpClient owner, Seeded seeded)
    {
        using HttpResponseMessage response = await owner.GetAsync(
            $"{Route}/preview?sourceType=Product&sourceId={seeded.ProductId}&variantId={seeded.VariantId}&template=ProductRestock");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await ReadJsonAsync(response);
    }

    // Seeds a quantity-tracked variant. With a Shopify count it is linked to a fresh connection whose workshop location
    // snapshot says that count, synced syncAge ago; the workshop holds workshopQuantity with allocated of it reserved.
    private async Task<Seeded> SeedAsync(
        string scenario,
        int? shopifyAvailable,
        TimeSpan syncAge,
        int workshopQuantity,
        int allocated,
        string? storefrontUrl = null)
    {
        Product product = NewProduct($"Restock {scenario} {Guid.NewGuid():N}");
        ProductVariant variant = NewVariant(product.Id);
        Guid connectionId = Guid.NewGuid();
        string account = $"{Guid.NewGuid():N}.myshopify.com";
        string workshopGid = $"gid://shopify/Location/{Guid.NewGuid():N}";
        string itemGid = $"gid://shopify/InventoryItem/{variant.Id:N}";
        await using PenguinPlankDbContext context = factory.CreateContext();
        context.AddRange(product, variant);
        await context.SaveChangesAsync();
        if (storefrontUrl is not null)
        {
            context.Add(NewListing(variant.Id, "Shopify", storefrontUrl));
        }

        context.Add(new InventoryBalance
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            LocationId = PhaseBReferenceData.WorkshopLocationId,
            Quantity = workshopQuantity,
        });
        context.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = account, ApiVersion = "2025-01" });
        await context.SaveChangesAsync();
        if (shopifyAvailable is int available)
        {
            context.Add(new ShopifyVariantLink
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                VariantId = variant.Id,
                ShopifyVariantId = $"gid://shopify/ProductVariant/{variant.Id:N}",
                ShopifyInventoryItemId = itemGid,
            });
            context.Add(new ShopifyInventorySnapshot
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                ShopifyInventoryItemId = itemGid,
                ShopifyLocationId = workshopGid,
                LocationName = "Workshop",
                Available = available,
                SyncedAtUtc = DateTimeOffset.UtcNow - syncAge,
            });
        }

        context.Add(new EntityMapping
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            Platform = "Shopify",
            Account = account,
            ExternalId = workshopGid,
            OwnerType = "Location",
            InternalId = PhaseBReferenceData.WorkshopLocationId,
        });
        await context.SaveChangesAsync();
        if (allocated > 0)
        {
            Event reservedFor = NewEvent($"Reserved {Guid.NewGuid():N}");
            context.Add(reservedFor);
            await context.SaveChangesAsync();
            context.Add(new InventoryAllocation
            {
                Id = Guid.NewGuid(),
                EventId = reservedFor.Id,
                VariantId = variant.Id,
                AllocatedQuantity = allocated,
                State = AllocationState.Reserved,
            });
            await context.SaveChangesAsync();
        }

        return new Seeded(product.Id, product.Name, variant.Id, connectionId);
    }

    // The workshop's Shopify location mapping is shared state, so each test removes the one it added.
    private async Task UnlinkWorkshopAsync(Seeded seeded)
    {
        await using PenguinPlankDbContext context = factory.CreateContext();
        await context.EntityMappings.Where(mapping => mapping.ConnectionId == seeded.ConnectionId).ExecuteDeleteAsync();
    }

    private sealed record Seeded(Guid ProductId, string ProductName, Guid VariantId, Guid ConnectionId);
}
