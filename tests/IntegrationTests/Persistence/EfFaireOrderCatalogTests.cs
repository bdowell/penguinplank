using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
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

    private static FaireOrder Order(string number) => new()
    {
        Id = Guid.NewGuid(),
        OrderNumber = number,
        OrderDate = new DateOnly(2026, 12, 2),
        ShipDate = new DateOnly(2026, 12, 10),
    };
}
