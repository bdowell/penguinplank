using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;
using PenguinPlank.Infrastructure.Wholesale;

namespace IntegrationTests.Persistence;

public sealed class EfFaireOrderCatalogTests(SqlServerDatabaseFixture fixture) : IClassFixture<SqlServerDatabaseFixture>
{
    [Fact]
    public async Task OrderNumber_UniqueIndexRejectsDuplicateAsync()
    {
        string number = Guid.NewGuid().ToString("N");
        await using PenguinPlankDbContext context = fixture.CreateContext();
        context.FaireOrders.Add(Order(number));
        await context.SaveChangesAsync();
        context.FaireOrders.Add(Order(number));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task MapLine_StaleVersionIsRejectedAndNoStockIsReservedAsync()
    {
        Guid orderId = Guid.NewGuid();
        Guid lineId = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.Products.Add(new Product { Id = productId, Name = "Board", PublicationState = PublicationState.Draft, ActiveFlag = true });
            context.ProductVariants.Add(new ProductVariant
            {
                Id = variantId,
                ProductId = productId,
                Sku = Guid.NewGuid().ToString("N"),
                TrackingMode = TrackingMode.Quantity,
                UnitOfMeasure = "each",
                ActiveFlag = true,
            });
            context.FaireOrders.Add(new FaireOrder { Id = orderId, OrderNumber = Guid.NewGuid().ToString("N"), OrderDate = new DateOnly(2026, 12, 2), ShipDate = new DateOnly(2026, 12, 10) });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = lineId, FaireOrderId = orderId, Description = "Board", Quantity = 1 });
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext writeContext = fixture.CreateContext();
        var catalog = new EfFaireOrderCatalog(writeContext, new GuidIdentifierGenerator(), TimeProvider.System, new EfConcurrentUpdateExecutor(writeContext));
        FaireOrderView order = (await catalog.ListAsync(CancellationToken.None)).Single(item => item.Id == orderId);
        string originalVersion = Assert.Single(order.Lines).ETag;
        Result first = await catalog.MapLineAsync(lineId, variantId, originalVersion, CancellationToken.None);
        Result stale = await catalog.MapLineAsync(lineId, variantId, originalVersion, CancellationToken.None);

        Assert.True(first.IsSuccess);
        Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
        await using PenguinPlankDbContext readContext = fixture.CreateContext();
        Assert.Equal(variantId, (await readContext.FaireOrderLines.SingleAsync(line => line.Id == lineId)).VariantId);
        Assert.Empty(await readContext.OrderReservations.ToListAsync());
        Assert.Empty(await readContext.InventoryAllocations.ToListAsync());
    }

    [Fact]
    public async Task List_MatchedLines_DescribeTheProductAndItsWoodAsync()
    {
        string token = Guid.NewGuid().ToString("N")[..8];
        Guid productId = Guid.NewGuid();
        Guid fromRecipe = Guid.NewGuid();
        Guid fromVariant = Guid.NewGuid();
        Guid noWood = Guid.NewGuid();
        Guid cherry = Guid.NewGuid();
        Guid walnut = Guid.NewGuid();
        Guid maple = Guid.NewGuid();
        Guid orderId = Guid.NewGuid();
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.Products.Add(new Product { Id = productId, Name = $"Bread Board {token}", PublicationState = PublicationState.Draft, ActiveFlag = true });
            foreach (Guid id in new[] { fromRecipe, fromVariant, noWood })
            {
                context.ProductVariants.Add(new ProductVariant { Id = id, ProductId = productId, Sku = $"BB-{id:N}", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each", ActiveFlag = true });
            }

            context.WoodSpecies.Add(new WoodSpecies { Id = cherry, Name = $"Cherry {token}" });
            context.WoodSpecies.Add(new WoodSpecies { Id = walnut, Name = $"Walnut {token}" });
            context.WoodSpecies.Add(new WoodSpecies { Id = maple, Name = $"Maple {token}" });
            context.VariantWoods.Add(new VariantWood { VariantId = fromVariant, WoodSpeciesId = maple, Proportion = 0.3m });
            context.VariantWoods.Add(new VariantWood { VariantId = fromVariant, WoodSpeciesId = walnut, Proportion = 0.7m });
            foreach (Guid variantId in new[] { fromRecipe, fromVariant })
            {
                Guid recipeId = Guid.NewGuid();
                Guid partId = Guid.NewGuid();
                context.LumberRecipes.Add(new LumberRecipe { Id = recipeId, VariantId = variantId });
                context.LumberRecipeParts.Add(new LumberRecipePart { Id = partId, LumberRecipeId = recipeId, Name = "Top", Grain = LumberGrain.Edge, LengthInches = 12, WidthInches = 8, ThicknessInches = 1 });
                context.LumberRecipeStrips.Add(new LumberRecipeStrip { Id = Guid.NewGuid(), LumberRecipePartId = partId, WoodSpeciesId = cherry, Count = 2, WidthInches = 4 });
            }

            context.FaireOrders.Add(new FaireOrder { Id = orderId, OrderNumber = Guid.NewGuid().ToString("N"), OrderDate = new DateOnly(2026, 12, 2), ShipDate = new DateOnly(2026, 12, 10) });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 0, Description = "Recipe wood", Quantity = 1, VariantId = fromRecipe });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 1, Description = "Variant wood", Quantity = 1, VariantId = fromVariant });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 2, Description = "No wood", Quantity = 1, VariantId = noWood });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 3, Description = "Unmatched", Quantity = 1 });
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext readContext = fixture.CreateContext();
        var catalog = new EfFaireOrderCatalog(readContext, new GuidIdentifierGenerator(), TimeProvider.System, new EfConcurrentUpdateExecutor(readContext));
        FaireOrderView order = (await catalog.ListAsync(CancellationToken.None)).Single(item => item.Id == orderId);

        Assert.Equal(
            [
                $"Bread Board {token} — Cherry {token}",
                $"Bread Board {token} — Walnut {token}, Maple {token}",
                $"Bread Board {token}",
                null,
            ],
            order.Lines.Select(line => line.ProductDescription));
    }

    [Fact]
    public async Task OrderCommands_LinkShipAndVerify_PersistAndRejectStaleVersionsAsync()
    {
        string token = Guid.NewGuid().ToString("N")[..8];
        Guid productId = Guid.NewGuid();
        Guid cherry = Guid.NewGuid();
        Guid walnut = Guid.NewGuid();
        Guid orderId = Guid.NewGuid();
        Guid lineId = Guid.NewGuid();
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.Products.Add(new Product { Id = productId, Name = "Bread Board", PublicationState = PublicationState.Draft, ActiveFlag = true });
            context.ProductVariants.Add(new ProductVariant { Id = cherry, ProductId = productId, Sku = $"BB-CH-{token}", Name = "Cherry", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each", ActiveFlag = true });
            context.ProductVariants.Add(new ProductVariant { Id = walnut, ProductId = productId, Sku = $"BB-WAL-{token}", Name = "Walnut", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each", ActiveFlag = true });
            context.FaireOrders.Add(new FaireOrder { Id = orderId, OrderNumber = Guid.NewGuid().ToString("N"), OrderDate = new DateOnly(2026, 12, 2), ShipDate = new DateOnly(2026, 12, 10) });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = lineId, FaireOrderId = orderId, Sku = $"BB-WAL-{token}", Description = "Walnut board", Quantity = 2, VariantId = cherry });
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext writeContext = fixture.CreateContext();
        var catalog = new EfFaireOrderCatalog(writeContext, new GuidIdentifierGenerator(), TimeProvider.System, new EfConcurrentUpdateExecutor(writeContext));
        FaireOrderView order = (await catalog.ListAsync(CancellationToken.None)).Single(item => item.Id == orderId);
        FaireOrderLineView line = Assert.Single(order.Lines);

        // The slip SKU names the walnut variant while the saved match is cherry, so the mismatch can be corrected.
        Assert.Equal(($"BB-CH-{token}", walnut, false), (line.MatchedSku, line.SkuVariantId, line.MatchVerified));
        Assert.True((await catalog.LinkShopifyOrderAsync(orderId, " #1042 ", order.ETag, CancellationToken.None)).IsSuccess);
        Assert.Equal(ErrorCode.StaleVersion, (await catalog.SetShippedAsync(orderId, true, order.ETag, CancellationToken.None)).Error.Code);
        Assert.Equal(ErrorCode.Validation, (await catalog.LinkShopifyOrderAsync(orderId, new string('9', 65), order.ETag, CancellationToken.None)).Error.Code);
        Assert.True((await catalog.VerifyLineMatchAsync(lineId, line.ETag, CancellationToken.None)).IsSuccess);

        await using (PenguinPlankDbContext readContext = fixture.CreateContext())
        {
            var reader = new EfFaireOrderCatalog(readContext, new GuidIdentifierGenerator(), TimeProvider.System, new EfConcurrentUpdateExecutor(readContext));
            FaireOrderView linked = (await reader.ListAsync(CancellationToken.None)).Single(item => item.Id == orderId);
            Assert.Equal("#1042", linked.ShopifyOrderReference);
            Assert.Null(linked.ShippedAtUtc);
            Assert.True(Assert.Single(linked.Lines).MatchVerified);
            Assert.True((await reader.SetShippedAsync(orderId, true, linked.ETag, CancellationToken.None)).IsSuccess);
            Assert.True((await reader.MapLineAsync(lineId, walnut, linked.Lines[0].ETag, CancellationToken.None)).IsSuccess);
        }

        await using PenguinPlankDbContext finalContext = fixture.CreateContext();
        FaireOrder saved = await finalContext.FaireOrders.SingleAsync(item => item.Id == orderId);
        FaireOrderLine savedLine = await finalContext.FaireOrderLines.SingleAsync(item => item.Id == lineId);
        Assert.NotNull(saved.ShippedAtUtc);
        Assert.Equal(walnut, savedLine.VariantId);
        Assert.Null(savedLine.MatchVerifiedAtUtc);
    }

    private static FaireOrder Order(string number) => new()
    {
        Id = Guid.NewGuid(),
        OrderNumber = number,
        OrderDate = new DateOnly(2026, 12, 2),
        ShipDate = new DateOnly(2026, 12, 10),
    };
}
