using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Costing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Infrastructure.Costing;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;

namespace IntegrationTests.Persistence;

/// <summary>The lumber plan on real SQL Server: saved recipes, wood type prices read by name, and a missing recipe reported.</summary>
public sealed class LumberPlanIntegrationTests(SqlServerDatabaseFixture fixture) : IClassFixture<SqlServerDatabaseFixture>
{
    [Fact]
    public async Task PlanAsync_SavedRecipeAndPricedWoodType_ReturnsBoardFeetAtTheWoodTypePriceAsync()
    {
        string token = Guid.NewGuid().ToString("N")[..8];
        string wood = $"Cherry {token} (4/4)";
        Guid productId = Guid.NewGuid();
        Guid withRecipe = Guid.NewGuid();
        Guid withoutRecipe = Guid.NewGuid();
        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            context.Products.Add(new Product { Id = productId, Name = "Bread Board", PublicationState = PublicationState.Draft, ActiveFlag = true });
            context.ProductVariants.Add(new ProductVariant { Id = withRecipe, ProductId = productId, Sku = $"BB-{token}-1", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each", ActiveFlag = true });
            context.ProductVariants.Add(new ProductVariant { Id = withoutRecipe, ProductId = productId, Sku = $"BB-{token}-2", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each", ActiveFlag = true });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            var store = new EfLumberRecipeStore(context, new EfConcurrentUpdateExecutor(context), new GuidIdentifierGenerator(), TimeProvider.System);
            Result created = await store.CreateAsync(
                new RecipeDraft(withRecipe, [new RecipePartDraft("Top", 1, LumberGrain.Edge, 12m, 8m, 1m, 50m, [new RecipeStripDraft(wood, 2, 4m, 5m)])]),
                CancellationToken.None);
            Assert.True(created.IsSuccess);
        }

        await using (PenguinPlankDbContext context = fixture.CreateContext())
        {
            WoodSpecies species = await context.WoodSpecies.SingleAsync(item => item.Name == wood);
            species.PricePerBoardFoot = 6.99m;
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext readContext = fixture.CreateContext();
        var service = new LumberPlanService(
            new EfLumberRecipeStore(readContext, new EfConcurrentUpdateExecutor(readContext), new GuidIdentifierGenerator(), TimeProvider.System),
            new EfWoodPriceReader(readContext));

        Result<LumberPlanResult> result = await service.PlanAsync([new OrderItemRequest(withRecipe, 3), new OrderItemRequest(withoutRecipe, 1)], CancellationToken.None);

        Assert.True(result.IsSuccess);
        LumberPlanRow row = Assert.Single(result.Value.Rows);
        Assert.Equal((wood, 3m, 6.99m, LumberPriceSource.WoodType), (row.Wood, row.BoardFeet, row.PricePerBoardFoot, row.PriceSource));
        Assert.Equal([withoutRecipe], result.Value.MissingRecipeVariantIds);
    }
}
