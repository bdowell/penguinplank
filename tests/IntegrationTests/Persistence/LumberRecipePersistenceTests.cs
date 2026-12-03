using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class LumberRecipePersistenceTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public LumberRecipePersistenceTests(SqlServerDatabaseFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task SaveChanges_RecipeWithMultipleWoods_PersistsAndEnforcesOnePerVariantAsync()
    {
        Guid variantId = Guid.NewGuid();
        Guid recipeId = Guid.NewGuid();
        Guid mapleId = Guid.NewGuid();
        Guid walnutId = Guid.NewGuid();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            Guid productId = Guid.NewGuid();
            context.Products.Add(new Product { Id = productId, Name = "Board" });
            context.ProductVariants.Add(new ProductVariant
            {
                Id = variantId,
                ProductId = productId,
                Sku = $"RECIPE-{variantId:N}",
                TrackingMode = TrackingMode.Quantity,
                UnitOfMeasure = "each",
            });
            context.WoodSpecies.AddRange(
                new WoodSpecies { Id = mapleId, Name = $"Maple-{mapleId:N}" },
                new WoodSpecies { Id = walnutId, Name = $"Walnut-{walnutId:N}" });
            context.LumberRecipes.Add(NewRecipe(recipeId, variantId));
            context.LumberRecipeStrips.AddRange(
                new LumberRecipeStrip { Id = Guid.NewGuid(), LumberRecipeId = recipeId, WoodSpeciesId = mapleId, Count = 2, WidthInches = 2, PricePerBoardFoot = 5.123456m },
                new LumberRecipeStrip { Id = Guid.NewGuid(), LumberRecipeId = recipeId, WoodSpeciesId = walnutId, Count = 4, WidthInches = 2 });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            LumberRecipe stored = await context.LumberRecipes.AsNoTracking().SingleAsync(recipe => recipe.Id == recipeId);
            List<LumberRecipeStrip> strips = await context.LumberRecipeStrips.AsNoTracking().Where(strip => strip.LumberRecipeId == recipeId).ToListAsync();
            Assert.Equal(LumberGrain.End, stored.Grain);
            Assert.NotEmpty(stored.RowVersion);
            Assert.Equal(2, strips.Count);
            Assert.Equal(5.123456m, strips.Single(strip => strip.WoodSpeciesId == mapleId).PricePerBoardFoot);
            Assert.Null(strips.Single(strip => strip.WoodSpeciesId == walnutId).PricePerBoardFoot);
        }

        await using PenguinPlankDbContext duplicate = _fixture.CreateContext();
        duplicate.LumberRecipes.Add(NewRecipe(Guid.NewGuid(), variantId));
        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());
        Assert.True(error.InnerException is SqlException sql && sql.Number is 2601 or 2627);
    }

    private static LumberRecipe NewRecipe(Guid id, Guid variantId) => new()
    {
        Id = id,
        VariantId = variantId,
        Grain = LumberGrain.End,
        LengthInches = 18,
        WidthInches = 12,
        ThicknessInches = 1.25m,
        WastePercent = 20,
    };
}
