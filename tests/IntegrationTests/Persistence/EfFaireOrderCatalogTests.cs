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
    public async Task OrderNumber_SameNumberOnFaireAndEtsy_IsAllowedAsync()
    {
        string number = Guid.NewGuid().ToString("N");
        await using PenguinPlankDbContext context = fixture.CreateContext();
        FaireOrder etsy = Order(number);
        etsy.Source = OrderSource.Etsy;
        context.FaireOrders.Add(Order(number));
        context.FaireOrders.Add(etsy);

        await context.SaveChangesAsync();

        Assert.Equal(2, await context.FaireOrders.CountAsync(order => order.OrderNumber == number));
    }

    [Fact]
    public async Task ImportEtsySlip_MatchIsRememberedForTheNextOrderAndShopifyLinkIsRefusedAsync()
    {
        Guid variantId = await AddVariantAsync();
        string first = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string second = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string listing = "Phone Stand " + Guid.NewGuid().ToString("N")[..8];

        await using (PenguinPlankDbContext writeContext = fixture.CreateContext())
        {
            EfFaireOrderCatalog catalog = Catalog(writeContext);
            Result<Guid> imported = await catalog.ImportAsync(EtsySlip(first, listing), CancellationToken.None);
            Assert.True(imported.IsSuccess, imported.IsFailure ? imported.Error.Message : null);
            Result<Guid> again = await catalog.ImportAsync(EtsySlip(first, listing), CancellationToken.None);
            Assert.Equal(ErrorCode.ImportAlreadyApplied, again.Error.Code);
            Assert.Contains("Etsy order", again.Error.Message, StringComparison.Ordinal);

            FaireOrderView order = (await catalog.ListAsync(CancellationToken.None)).Single(item => item.Id == imported.Value);
            Assert.Equal("Etsy", order.Source);
            FaireOrderLineView line = Assert.Single(order.Lines);
            Assert.Null(line.Sku);
            Assert.Null(line.VariantId);
            Assert.Equal($"{listing} (Wood Type: Walnut)", line.Description);
            Assert.True((await catalog.MapLineAsync(line.Id, variantId, line.ETag, CancellationToken.None)).IsSuccess);

            Result link = await catalog.LinkShopifyOrderAsync(order.Id, "#1042", order.ETag, CancellationToken.None);
            Assert.Equal(ErrorCode.Validation, link.Error.Code);
        }

        await using (PenguinPlankDbContext writeContext = fixture.CreateContext())
        {
            EfFaireOrderCatalog catalog = Catalog(writeContext);
            Result<Guid> next = await catalog.ImportAsync(EtsySlip(second, listing.ToUpperInvariant()), CancellationToken.None);
            FaireOrderView order = (await catalog.ListAsync(CancellationToken.None)).Single(item => item.Id == next.Value);
            Assert.Equal(variantId, Assert.Single(order.Lines).VariantId);
        }

        await using PenguinPlankDbContext readContext = fixture.CreateContext();
        Assert.Null((await readContext.FaireOrders.SingleAsync(order => order.Source == OrderSource.Etsy && order.OrderNumber == first)).ShopifyOrderReference);
        Assert.Empty(await readContext.OrderReservations.ToListAsync());
    }

    private static EfFaireOrderCatalog Catalog(PenguinPlankDbContext context) =>
        new(context, new GuidIdentifierGenerator(), TimeProvider.System, new EfConcurrentUpdateExecutor(context));

    private async Task<Guid> AddVariantAsync()
    {
        Guid productId = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        await using PenguinPlankDbContext context = fixture.CreateContext();
        context.Products.Add(new Product { Id = productId, Name = "Phone Stand", PublicationState = PublicationState.Draft, ActiveFlag = true });
        context.ProductVariants.Add(new ProductVariant
        {
            Id = variantId,
            ProductId = productId,
            Sku = Guid.NewGuid().ToString("N"),
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        });
        await context.SaveChangesAsync();
        return variantId;
    }

    // A one-item Etsy slip laid out like a real one: details on the left, the item column on the right.
    private static byte[] EtsySlip(string orderNumber, string title)
    {
        var pdf = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        var regular = pdf.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        var bold = pdf.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.HelveticaBold);
        var page = pdf.AddPage(612, 792);
        void Text(string text, double x, double y, bool isBold = false) =>
            page.AddText(text, 9, new UglyToad.PdfPig.Core.PdfPoint(x, y), isBold ? bold : regular);
        Text("penguinplank.etsy.com", 90, 633);
        Text("1 item", 174, 588, true);
        Text("Scheduled to ship by", 36, 513, true);
        Text("Dec 10, 2026", 36, 501);
        Text("Order", 36, 393, true);
        Text("#" + orderNumber, 36, 381);
        Text("Order date", 36, 357, true);
        Text("Dec 8, 2026", 36, 345);
        Text(title, 228, 555, true);
        Text("1 x $34.00", 500, 555);
        Text("Wood Type: Walnut", 228, 541);
        Text("Item total", 397, 478);
        Text("$34.00", 520, 478);
        return pdf.Build();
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
