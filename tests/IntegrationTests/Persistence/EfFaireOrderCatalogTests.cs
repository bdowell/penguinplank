using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Domain.Production;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.IdentityAdministration;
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
    public async Task Import_IdenticalOrderNumbers_AreScopedToTheirChannelAsync()
    {
        string number = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await using PenguinPlankDbContext context = fixture.CreateContext();
        EfFaireOrderCatalog catalog = Catalog(context);

        Result<FaireImportOutcome> etsy = await catalog.ImportAsync(EtsySlip(number, "Phone Stand"), false, CancellationToken.None);
        Result<FaireImportOutcome> faire = await catalog.ImportAsync(Slip(number, "Harbor Home"), false, CancellationToken.None);
        Result<FaireImportOutcome> reimport = await catalog.ImportAsync(Slip(number, "Harbor Home"), false, CancellationToken.None);

        Assert.True(etsy.IsSuccess);
        Assert.True(faire.IsSuccess);
        Assert.NotEqual(etsy.Value.OrderId, faire.Value.OrderId);
        Assert.Equal(faire.Value.OrderId, reimport.Value.OrderId);
        IReadOnlyList<OrderDeadlineView> deadlines = await catalog.ListOpenDeadlinesAsync(CancellationToken.None);
        Assert.Equal("Etsy", Assert.Single(deadlines, item => item.OrderId == etsy.Value.OrderId).Channel);
        Assert.Equal("Faire", Assert.Single(deadlines, item => item.OrderId == faire.Value.OrderId).Channel);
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
            Result<FaireImportOutcome> imported = await catalog.ImportAsync(EtsySlip(first, listing), false, CancellationToken.None);
            Assert.True(imported.IsSuccess, imported.IsFailure ? imported.Error.Message : null);
            Result<FaireImportOutcome> again = await catalog.ImportAsync(EtsySlip(first, listing), false, CancellationToken.None);
            Assert.Equal(ErrorCode.ImportAlreadyApplied, again.Error.Code);
            Assert.Contains("Etsy order", again.Error.Message, StringComparison.Ordinal);

            FaireOrderView order = (await catalog.ListAsync(CancellationToken.None)).Single(item => item.Id == imported.Value.OrderId);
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
            Result<FaireImportOutcome> next = await catalog.ImportAsync(EtsySlip(second, listing.ToUpperInvariant()), false, CancellationToken.None);
            FaireOrderView order = (await catalog.ListAsync(CancellationToken.None)).Single(item => item.Id == next.Value.OrderId);
            Assert.Equal(variantId, Assert.Single(order.Lines).VariantId);
        }

        await using PenguinPlankDbContext readContext = fixture.CreateContext();
        Assert.Null((await readContext.FaireOrders.SingleAsync(order => order.Source == OrderSource.Etsy && order.OrderNumber == first)).ShopifyOrderReference);
        Assert.Empty(await readContext.OrderReservations.ToListAsync());
    }

    private static EfFaireOrderCatalog Catalog(PenguinPlankDbContext context) =>
        Catalog(context, new TestActorContextAccessor());

    private static EfFaireOrderCatalog Catalog(PenguinPlankDbContext context, IActorContextAccessor actorContext) =>
        new(context, new GuidIdentifierGenerator(), TimeProvider.System, new EfConcurrentUpdateExecutor(context), actorContext, Microsoft.Extensions.Logging.Abstractions.NullLogger<EfFaireOrderCatalog>.Instance);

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
        EfFaireOrderCatalog catalog = Catalog(writeContext);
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
        EfFaireOrderCatalog catalog = Catalog(readContext);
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
        EfFaireOrderCatalog catalog = Catalog(writeContext);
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
            EfFaireOrderCatalog reader = Catalog(readContext);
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

    [Fact]
    public async Task Import_RetailerName_IsStoredKeptWhenCorrectedByHandAndReplacedOnlyWhenAskedAsync()
    {
        string number = "R" + Guid.NewGuid().ToString("N")[..10];
        await using PenguinPlankDbContext context = fixture.CreateContext();
        EfFaireOrderCatalog catalog = Catalog(context);

        // A new slip stores the retailer it names.
        Result<FaireImportOutcome> first = await catalog.ImportAsync(Slip(number, "Cedar & Pine"), false, CancellationToken.None);
        Assert.Equal((false, true), (first.Value.AlreadyCataloged, first.Value.RetailerNameUpdated));
        FaireOrderView imported = (await catalog.ListAsync(CancellationToken.None)).Single(item => item.Id == first.Value.OrderId);
        Assert.Equal(("Cedar & Pine", false), (imported.RetailerName, imported.RetailerNameSetManually));

        // The owner corrects the name; a reimport keeps the correction.
        Assert.True((await catalog.SetRetailerNameAsync(imported.Id, "  Cedar and Pine Goods ", imported.ETag, CancellationToken.None)).IsSuccess);
        Result<FaireImportOutcome> reimport = await catalog.ImportAsync(Slip(number, "Cedar & Pine"), false, CancellationToken.None);
        Assert.Equal((imported.Id, true, false), (reimport.Value.OrderId, reimport.Value.AlreadyCataloged, reimport.Value.RetailerNameUpdated));

        // Only an explicit replace takes the slip's name again.
        Result<FaireImportOutcome> replaced = await catalog.ImportAsync(Slip(number, "Cedar & Pine"), true, CancellationToken.None);
        Assert.True(replaced.Value.RetailerNameUpdated);

        await using PenguinPlankDbContext readContext = fixture.CreateContext();
        FaireOrder saved = await readContext.FaireOrders.SingleAsync(item => item.Id == imported.Id);
        Assert.Equal(("Cedar & Pine", false), (saved.RetailerName, saved.RetailerNameSetManually));
        Assert.Equal(1, await readContext.FaireOrders.CountAsync(item => item.OrderNumber == number));
        Assert.Equal(1, await readContext.FaireOrderLines.CountAsync(line => line.FaireOrderId == imported.Id));
    }

    [Fact]
    public async Task Import_SlipWithoutRetailer_KeepsTheNameEnteredByHandAsync()
    {
        string number = "N" + Guid.NewGuid().ToString("N")[..10];
        await using PenguinPlankDbContext context = fixture.CreateContext();
        EfFaireOrderCatalog catalog = Catalog(context);
        Result<FaireImportOutcome> first = await catalog.ImportAsync(Slip(number, retailer: null), false, CancellationToken.None);
        FaireOrderView order = (await catalog.ListAsync(CancellationToken.None)).Single(item => item.Id == first.Value.OrderId);
        Assert.Null(order.RetailerName);

        await catalog.SetRetailerNameAsync(order.Id, "Harbor Home", order.ETag, CancellationToken.None);
        Result<FaireImportOutcome> again = await catalog.ImportAsync(Slip(number, retailer: null), true, CancellationToken.None);

        Assert.False(again.Value.RetailerNameUpdated);
        await using PenguinPlankDbContext readContext = fixture.CreateContext();
        Assert.Equal("Harbor Home", (await readContext.FaireOrders.SingleAsync(item => item.Id == order.Id)).RetailerName);
    }

    [Fact]
    public async Task ListOpenDeadlines_ReturnsOpenOrdersWithRetailerAndUnitsAndNoShippedOrdersAsync()
    {
        Guid open = Guid.NewGuid();
        Guid shipped = Guid.NewGuid();
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.FaireOrders.Add(new FaireOrder { Id = open, OrderNumber = Guid.NewGuid().ToString("N"), OrderDate = new DateOnly(2026, 12, 2), ShipDate = new DateOnly(2026, 12, 10), RetailerName = "Harbor Home" });
            context.FaireOrders.Add(new FaireOrder { Id = shipped, OrderNumber = Guid.NewGuid().ToString("N"), OrderDate = new DateOnly(2026, 12, 2), ShipDate = new DateOnly(2026, 12, 10), ShippedAtUtc = DateTimeOffset.UtcNow });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = open, Position = 0, Description = "Board", Quantity = 3 });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = open, Position = 1, Description = "Tray", Quantity = 2 });
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext readContext = fixture.CreateContext();
        EfFaireOrderCatalog catalog = Catalog(readContext);
        IReadOnlyList<OrderDeadlineView> deadlines = await catalog.ListOpenDeadlinesAsync(CancellationToken.None);

        OrderDeadlineView listed = Assert.Single(deadlines, item => item.OrderId == open);
        Assert.Equal(("Faire", "Harbor Home", 5), (listed.Channel, listed.RetailerName, listed.OrderedUnits));
        Assert.DoesNotContain(deadlines, item => item.OrderId == shipped);
    }

    private static byte[] Slip(string number, string? retailer)
    {
        var pdf = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        var page = pdf.AddPage(612, 792);
        void Text(string text, double x, double y) => page.AddText(text, 10, new UglyToad.PdfPig.Core.PdfPoint(x, y), font);

        Text("PACKING SLIP", 80, 740);
        Text("Order #", 80, 700);
        Text(number, 80, 680);
        Text("Order Date", 80, 660);
        Text("Dec 2, 2026", 80, 640);
        Text("Ship Date", 80, 620);
        Text("Dec 10, 2026", 80, 600);
        if (retailer is not null)
        {
            Text("Ship To", 300, 700);
            Text(retailer, 300, 680);
        }

        Text("SKU", 80, 550);
        Text("Item", 150, 550);
        Text("Qty.", 350, 550);
        Text("WSP", 380, 550);
        Text("Subtotal", 500, 550);
        Text("Cherry cutting board", 150, 520);
        Text("2", 355, 520);
        Text("$15.00", 380, 520);
        Text("$30.00", 500, 520);
        Text("Item Subtotals", 80, 430);
        Text("2", 355, 430);
        return pdf.Build();
    }

    private static FaireOrder Order(string number) => new()
    {
        Id = Guid.NewGuid(),
        OrderNumber = number,
        OrderDate = new DateOnly(2026, 12, 2),
        ShipDate = new DateOnly(2026, 12, 10),
    };

    [Fact]
    public async Task GetRemovalInfoAsync_OrderNotFound_ReturnsNotFoundAsync()
    {
        await using PenguinPlankDbContext context = fixture.CreateContext();
        EfFaireOrderCatalog catalog = Catalog(context);

        Result<OrderRemovalInfo> result = await catalog.GetRemovalInfoAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task GetRemovalInfoAsync_CleanOrder_CanBeRemovedAsync()
    {
        Guid orderId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        Guid variant1Id = Guid.NewGuid();
        Guid variant2Id = Guid.NewGuid();
        string sku1 = "SKU-" + Guid.NewGuid().ToString("N")[..8];
        string sku2 = "SKU-" + Guid.NewGuid().ToString("N")[..8];
        string orderNumber = "F-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.Products.Add(new Product { Id = productId, Name = "Board", PublicationState = PublicationState.Draft, ActiveFlag = true });
            context.ProductVariants.Add(new ProductVariant { Id = variant1Id, ProductId = productId, Sku = sku1, Name = "Small", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each", ActiveFlag = true });
            context.ProductVariants.Add(new ProductVariant { Id = variant2Id, ProductId = productId, Sku = sku2, Name = "Large", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each", ActiveFlag = true });
            context.FaireOrders.Add(new FaireOrder { Id = orderId, Source = OrderSource.Faire, OrderNumber = orderNumber, OrderDate = new DateOnly(2026, 12, 2), ShipDate = new DateOnly(2026, 12, 10) });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 0, Description = "Small Board", Quantity = 3, VariantId = variant1Id });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 1, Description = "Large Board", Quantity = 2, VariantId = variant2Id });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext readContext = fixture.CreateContext())
        {
            EfFaireOrderCatalog catalog = Catalog(readContext);
            Result<OrderRemovalInfo> result = await catalog.GetRemovalInfoAsync(orderId, CancellationToken.None);

            Assert.True(result.IsSuccess);
            OrderRemovalInfo info = result.Value;
            Assert.True(info.CanRemove);
            Assert.False(info.HasWorkshopHistory);
            Assert.False(info.HasFulfillmentHistory);
            Assert.False(info.IsExcluded);
            Assert.Equal("Faire", info.Marketplace);
            Assert.Equal(orderNumber, info.OrderNumber);
            Assert.Equal(5, info.AffectedUnits);
            Assert.Equal(2, info.AffectedVariants.Count);

            VariantImpact small = Assert.Single(info.AffectedVariants, v => v.Sku == sku1);
            Assert.Equal("Small", small.Name);
            Assert.Equal(3, small.Units);

            VariantImpact large = Assert.Single(info.AffectedVariants, v => v.Sku == sku2);
            Assert.Equal("Large", large.Name);
            Assert.Equal(2, large.Units);
        }
    }

    [Fact]
    public async Task GetRemovalInfoAsync_OrderWithProductionBatch_CannotBeRemovedAsync()
    {
        Guid orderId = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        Guid workflowId = Guid.NewGuid();
        string sku = "SKU-" + Guid.NewGuid().ToString("N")[..8];
        string orderNumber = "F-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.Products.Add(new Product { Id = productId, Name = "Board", PublicationState = PublicationState.Draft, ActiveFlag = true });
            context.ProductVariants.Add(new ProductVariant { Id = variantId, ProductId = productId, Sku = sku, TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each", ActiveFlag = true });
            context.FaireOrders.Add(new FaireOrder { Id = orderId, Source = OrderSource.Faire, OrderNumber = orderNumber, OrderDate = new DateOnly(2026, 12, 2), ShipDate = new DateOnly(2026, 12, 10) });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 0, Description = "Board", Quantity = 3, VariantId = variantId });
            context.Set<ProductionWorkflow>().Add(new ProductionWorkflow { Id = workflowId, Name = "Standard", ActiveFlag = true });
            context.Set<ProductionBatch>().Add(new ProductionBatch
            {
                Id = Guid.NewGuid(),
                ProductionWorkflowId = workflowId,
                VariantId = variantId,
                PlannedQuantity = 3,
                Priority = 1,
                SourceOrderId = orderId,
                SourceOrderChannel = "Faire",
                SourceOrderNumber = orderNumber
            });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext readContext = fixture.CreateContext())
        {
            EfFaireOrderCatalog catalog = Catalog(readContext);
            Result<OrderRemovalInfo> result = await catalog.GetRemovalInfoAsync(orderId, CancellationToken.None);

            Assert.True(result.IsSuccess);
            OrderRemovalInfo info = result.Value;
            Assert.False(info.CanRemove);
            Assert.True(info.HasWorkshopHistory);
            Assert.False(info.HasFulfillmentHistory);
            Assert.False(info.IsExcluded);
        }
    }

    [Fact]
    public async Task GetRemovalInfoAsync_ShippedOrder_CannotBeRemovedAsync()
    {
        Guid orderId = Guid.NewGuid();
        string orderNumber = "E-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.FaireOrders.Add(new FaireOrder
            {
                Id = orderId,
                Source = OrderSource.Etsy,
                OrderNumber = orderNumber,
                OrderDate = new DateOnly(2026, 12, 2),
                ShipDate = new DateOnly(2026, 12, 10),
                ShippedAtUtc = DateTimeOffset.UtcNow
            });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 0, Description = "Item", Quantity = 1 });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext readContext = fixture.CreateContext())
        {
            EfFaireOrderCatalog catalog = Catalog(readContext);
            Result<OrderRemovalInfo> result = await catalog.GetRemovalInfoAsync(orderId, CancellationToken.None);

            Assert.True(result.IsSuccess);
            OrderRemovalInfo info = result.Value;
            Assert.False(info.CanRemove);
            Assert.False(info.HasWorkshopHistory);
            Assert.True(info.HasFulfillmentHistory);
            Assert.Equal("Etsy", info.Marketplace);
        }
    }

    [Fact]
    public async Task GetRemovalInfoAsync_OrderWithShopifyLink_CannotBeRemovedAsync()
    {
        Guid orderId = Guid.NewGuid();
        string orderNumber = "F-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.FaireOrders.Add(new FaireOrder
            {
                Id = orderId,
                Source = OrderSource.Faire,
                OrderNumber = orderNumber,
                OrderDate = new DateOnly(2026, 12, 2),
                ShipDate = new DateOnly(2026, 12, 10),
                ShopifyOrderReference = "#1042"
            });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 0, Description = "Item", Quantity = 2 });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext readContext = fixture.CreateContext())
        {
            EfFaireOrderCatalog catalog = Catalog(readContext);
            Result<OrderRemovalInfo> result = await catalog.GetRemovalInfoAsync(orderId, CancellationToken.None);

            Assert.True(result.IsSuccess);
            OrderRemovalInfo info = result.Value;
            Assert.False(info.CanRemove);
            Assert.False(info.HasWorkshopHistory);
            Assert.True(info.HasFulfillmentHistory);
        }
    }

    [Fact]
    public async Task GetRemovalInfoAsync_ExcludedOrder_IsMarkedExcludedAsync()
    {
        Guid orderId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        string orderNumber = "W-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            // Add a minimal user for FK constraint
            context.Users.Add(new AppUser { Id = userId, UserName = "test", Email = "test@example.com" });
            
            context.FaireOrders.Add(new FaireOrder
            {
                Id = orderId,
                Source = OrderSource.Willaphant,
                OrderNumber = orderNumber,
                OrderDate = new DateOnly(2026, 12, 2),
                ShipDate = new DateOnly(2026, 12, 10)
            });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 0, Description = "Item", Quantity = 1 });
            context.Set<ExcludedOrder>().Add(new ExcludedOrder
            {
                Id = Guid.NewGuid(),
                FaireOrderId = orderId,
                ExcludedAtUtc = DateTimeOffset.UtcNow,
                ExcludedByUserId = userId,
                Reason = "Cancelled by customer"
            });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext readContext = fixture.CreateContext())
        {
            EfFaireOrderCatalog catalog = Catalog(readContext);
            Result<OrderRemovalInfo> result = await catalog.GetRemovalInfoAsync(orderId, CancellationToken.None);

            Assert.True(result.IsSuccess);
            OrderRemovalInfo info = result.Value;
            Assert.True(info.IsExcluded);
            Assert.Equal("Willaphant", info.Marketplace);
            Assert.Equal(orderNumber, info.OrderNumber);
        }
    }

    [Fact]
    public async Task ExcludeOrderAsync_ValidOrder_CreatesExclusionRecordAsync()
    {
        Guid orderId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        string orderNumber = "F-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string etag;

        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.Users.Add(new AppUser { Id = userId, UserName = "test", Email = "test@example.com" });
            context.FaireOrders.Add(new FaireOrder
            {
                Id = orderId,
                Source = OrderSource.Faire,
                OrderNumber = orderNumber,
                OrderDate = new DateOnly(2026, 12, 2),
                ShipDate = new DateOnly(2026, 12, 10)
            });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext writeContext = fixture.CreateContext())
        {
            FaireOrder order = await writeContext.FaireOrders.SingleAsync(o => o.Id == orderId);
            etag = ETag.Encode(order.RowVersion);

            var actorContext = new TestActorContextAccessor();
            actorContext.SetCurrent(new ActorContext(userId, Role.Owner));
            EfFaireOrderCatalog catalog = Catalog(writeContext, actorContext);

            Result<Guid> result = await catalog.ExcludeOrderAsync(orderId, etag, "Duplicate order", CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Equal(orderId, result.Value);
        }

        await using (PenguinPlankDbContext readContext = fixture.CreateContext())
        {
            ExcludedOrder? excluded = await readContext.Set<ExcludedOrder>().SingleOrDefaultAsync(e => e.FaireOrderId == orderId);
            Assert.NotNull(excluded);
            Assert.Equal(orderId, excluded.FaireOrderId);
            Assert.Equal(userId, excluded.ExcludedByUserId);
            Assert.Equal("Duplicate order", excluded.Reason);
        }
    }

    [Fact]
    public async Task ExcludeOrderAsync_OrderNotFound_ReturnsNotFoundAsync()
    {
        Guid userId = Guid.NewGuid();
        Guid nonExistentOrderId = Guid.NewGuid();

        await using PenguinPlankDbContext context = fixture.CreateContext();
        context.Users.Add(new AppUser { Id = userId, UserName = "test", Email = "test@example.com" });
        await context.SaveChangesAsync();

        var actorContext = new TestActorContextAccessor();
        actorContext.SetCurrent(new ActorContext(userId, Role.Owner));
        EfFaireOrderCatalog catalog = Catalog(context, actorContext);

        Result<Guid> result = await catalog.ExcludeOrderAsync(nonExistentOrderId, ETag.Encode([1, 2, 3, 4, 5, 6, 7, 8]), null, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Contains("no longer exists", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExcludeOrderAsync_AlreadyExcluded_ReturnsValidationErrorAsync()
    {
        Guid orderId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        string orderNumber = "F-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string etag;

        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.Users.Add(new AppUser { Id = userId, UserName = "test", Email = "test@example.com" });
            context.FaireOrders.Add(new FaireOrder
            {
                Id = orderId,
                Source = OrderSource.Faire,
                OrderNumber = orderNumber,
                OrderDate = new DateOnly(2026, 12, 2),
                ShipDate = new DateOnly(2026, 12, 10)
            });
            context.Set<ExcludedOrder>().Add(new ExcludedOrder
            {
                Id = Guid.NewGuid(),
                FaireOrderId = orderId,
                ExcludedAtUtc = DateTimeOffset.UtcNow,
                ExcludedByUserId = userId,
                Reason = "Already excluded"
            });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext writeContext = fixture.CreateContext())
        {
            FaireOrder order = await writeContext.FaireOrders.SingleAsync(o => o.Id == orderId);
            etag = ETag.Encode(order.RowVersion);

            var actorContext = new TestActorContextAccessor();
            actorContext.SetCurrent(new ActorContext(userId, Role.Owner));
            EfFaireOrderCatalog catalog = Catalog(writeContext, actorContext);

            Result<Guid> result = await catalog.ExcludeOrderAsync(orderId, etag, "Try again", CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.Validation, result.Error.Code);
            Assert.Contains("already excluded", result.Error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ExcludeOrderAsync_StaleETag_ReturnsStaleVersionErrorAsync()
    {
        Guid orderId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        string orderNumber = "F-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string staleEtag;

        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.Users.Add(new AppUser { Id = userId, UserName = "test", Email = "test@example.com" });
            var order = new FaireOrder
            {
                Id = orderId,
                Source = OrderSource.Faire,
                OrderNumber = orderNumber,
                OrderDate = new DateOnly(2026, 12, 2),
                ShipDate = new DateOnly(2026, 12, 10)
            };
            context.FaireOrders.Add(order);
            await context.SaveChangesAsync();
            staleEtag = ETag.Encode(order.RowVersion);
        }

        await using (PenguinPlankDbContext updateContext = fixture.CreateContext())
        {
            FaireOrder order = await updateContext.FaireOrders.SingleAsync(o => o.Id == orderId);
            order.RetailerName = "Updated Retailer";
            await updateContext.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext writeContext = fixture.CreateContext())
        {
            var actorContext = new TestActorContextAccessor();
            actorContext.SetCurrent(new ActorContext(userId, Role.Owner));
            EfFaireOrderCatalog catalog = Catalog(writeContext, actorContext);

            Result<Guid> result = await catalog.ExcludeOrderAsync(orderId, staleEtag, "Should fail", CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        }
    }

    [Fact]
    public async Task ExcludeOrderAsync_NoActor_ReturnsForbiddenAsync()
    {
        Guid orderId = Guid.NewGuid();
        string orderNumber = "F-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string etag;

        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.FaireOrders.Add(new FaireOrder
            {
                Id = orderId,
                Source = OrderSource.Faire,
                OrderNumber = orderNumber,
                OrderDate = new DateOnly(2026, 12, 2),
                ShipDate = new DateOnly(2026, 12, 10)
            });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext writeContext = fixture.CreateContext())
        {
            FaireOrder order = await writeContext.FaireOrders.SingleAsync(o => o.Id == orderId);
            etag = ETag.Encode(order.RowVersion);

            var actorContext = new TestActorContextAccessor(); // No actor set
            EfFaireOrderCatalog catalog = Catalog(writeContext, actorContext);

            Result<Guid> result = await catalog.ExcludeOrderAsync(orderId, etag, null, CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        }
    }

    [Fact]
    public async Task ListAsync_ExcludedAndNonExcludedOrders_IsExcludedIsPopulatedCorrectlyAsync()
    {
        Guid excludedOrderId = Guid.NewGuid();
        Guid normalOrderId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        string excludedOrderNumber = "E-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string normalOrderNumber = "N-" + Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);

        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.Users.Add(new AppUser { Id = userId, UserName = "test", Email = "test@example.com" });
            context.FaireOrders.Add(new FaireOrder
            {
                Id = excludedOrderId,
                Source = OrderSource.Faire,
                OrderNumber = excludedOrderNumber,
                OrderDate = new DateOnly(2026, 12, 2),
                ShipDate = new DateOnly(2026, 12, 10)
            });
            context.FaireOrders.Add(new FaireOrder
            {
                Id = normalOrderId,
                Source = OrderSource.Faire,
                OrderNumber = normalOrderNumber,
                OrderDate = new DateOnly(2026, 12, 3),
                ShipDate = new DateOnly(2026, 12, 11)
            });
            context.Set<ExcludedOrder>().Add(new ExcludedOrder
            {
                Id = Guid.NewGuid(),
                FaireOrderId = excludedOrderId,
                ExcludedAtUtc = DateTimeOffset.UtcNow,
                ExcludedByUserId = userId,
                Reason = "Test exclusion"
            });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext readContext = fixture.CreateContext())
        {
            EfFaireOrderCatalog catalog = Catalog(readContext);
            IReadOnlyList<FaireOrderView> orders = await catalog.ListAsync(CancellationToken.None);

            FaireOrderView excludedOrder = Assert.Single(orders, o => o.Id == excludedOrderId);
            FaireOrderView normalOrder = Assert.Single(orders, o => o.Id == normalOrderId);

            Assert.True(excludedOrder.IsExcluded);
            Assert.False(normalOrder.IsExcluded);
        }
    }

    private sealed class TestActorContextAccessor : IActorContextAccessor
    {
        public ActorContext? Current { get; private set; }

        public void SetCurrent(ActorContext actor)
        {
            ArgumentNullException.ThrowIfNull(actor);
            Current = actor;
        }
    }
}
