using IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Proves that AddLumberRecipeParts keeps existing recipes: each becomes a one-part recipe named "Main" with its
/// grain, dimensions, waste and strips intact, and the migration can be reversed.
/// </summary>
public sealed class LumberRecipePartsMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261204133340_AddWoodTypePrices";
    private const string PartsMigration = "20261204142441_AddLumberRecipeParts";

    private readonly string _databaseName = $"PenguinPlank_Migration_{Guid.NewGuid():N}";

    public async Task InitializeAsync()
    {
        await using SqlConnection connection = new(SqlServerTestEnvironment.ServerConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new($"CREATE DATABASE [{_databaseName}]", connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        await using SqlConnection connection = new(SqlServerTestEnvironment.ServerConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new(
            $"IF DB_ID(N'{_databaseName}') IS NOT NULL BEGIN ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]; END",
            connection);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Up_ExistingRecipe_BecomesAOnePartRecipeWithItsValuesAndStripsAsync()
    {
        await using PenguinPlankDbContext context = CreateContext();
        await context.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        (Guid recipeId, Guid woodId) = await SeedOldRecipeAsync(context);

        await context.GetService<IMigrator>().MigrateAsync(PartsMigration);

        await using SqlConnection connection = await OpenAsync();
        Assert.Equal(
            ("Main", 0, 1, "End", 18m, 12m, 1.25m, 20m),
            await ReadPartAsync(connection, recipeId));
        Assert.Equal(1, await ScalarAsync<int>(connection, $"SELECT COUNT(*) FROM LumberRecipeStrips WHERE LumberRecipePartId = '{recipeId}' AND WoodSpeciesId = '{woodId}' AND [Count] = 6 AND PricePerBoardFoot = 7.5"));
        Assert.Equal(0, await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('LumberRecipes') AND name IN ('Grain','LengthInches','WidthInches','ThicknessInches','WastePercent')"));
    }

    [Fact]
    public async Task Down_RecipeWithTwoParts_KeepsOnlyTheFirstPartAsTheRecipeAsync()
    {
        await using PenguinPlankDbContext context = CreateContext();
        await context.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        (Guid recipeId, Guid woodId) = await SeedOldRecipeAsync(context);
        await context.GetService<IMigrator>().MigrateAsync(PartsMigration);
        Guid secondPartId = Guid.NewGuid();
        await using (SqlConnection connection = await OpenAsync())
        {
            await ExecuteAsync(connection, $"INSERT INTO LumberRecipeParts (Id, LumberRecipeId, Name, SortOrder, Quantity, Grain, LengthInches, WidthInches, ThicknessInches, WastePercent, CreatedAtUtc, UpdatedAtUtc) VALUES ('{secondPartId}', '{recipeId}', N'Top', 1, 2, 'Face', 10, 6, 0.75, 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())");
            await ExecuteAsync(connection, $"INSERT INTO LumberRecipeStrips (Id, LumberRecipePartId, WoodSpeciesId, [Count], WidthInches, PricePerBoardFoot, CreatedAtUtc, UpdatedAtUtc) VALUES (NEWID(), '{secondPartId}', '{woodId}', 1, 6, 9, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())");
        }

        await context.GetService<IMigrator>().MigrateAsync(PreviousMigration);

        await using SqlConnection after = await OpenAsync();
        Assert.Equal(1, await ScalarAsync<int>(after, $"SELECT COUNT(*) FROM LumberRecipes WHERE Id = '{recipeId}' AND Grain = 'End' AND LengthInches = 18 AND WidthInches = 12 AND ThicknessInches = 1.25 AND WastePercent = 20"));
        Assert.Equal(1, await ScalarAsync<int>(after, $"SELECT COUNT(*) FROM LumberRecipeStrips WHERE LumberRecipeId = '{recipeId}'"));
        Assert.Equal(0, await ScalarAsync<int>(after, "SELECT COUNT(*) FROM sys.tables WHERE name = 'LumberRecipeParts'"));
    }

    private PenguinPlankDbContext CreateContext() => new(
        new DbContextOptionsBuilder<PenguinPlankDbContext>()
            .UseSqlServer(SqlServerTestEnvironment.ForDatabase(SqlServerTestEnvironment.ServerConnectionString, _databaseName))
            .Options);

    private async Task<SqlConnection> OpenAsync()
    {
        var connection = new SqlConnection(SqlServerTestEnvironment.ForDatabase(SqlServerTestEnvironment.ServerConnectionString, _databaseName));
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<(Guid RecipeId, Guid WoodId)> SeedOldRecipeAsync(PenguinPlankDbContext context)
    {
        Guid productId = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        Guid woodId = Guid.NewGuid();
        Guid recipeId = Guid.NewGuid();
        context.Products.Add(new Product { Id = productId, Name = "Board" });
        context.ProductVariants.Add(new ProductVariant
        {
            Id = variantId,
            ProductId = productId,
            Sku = $"MIG-{variantId:N}",
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
        });
        context.WoodSpecies.Add(new WoodSpecies { Id = woodId, Name = $"Maple-{woodId:N}" });
        await context.SaveChangesAsync();
        string connectionString = context.Database.GetConnectionString()!;
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await ExecuteAsync(connection, $"INSERT INTO LumberRecipes (Id, VariantId, Grain, LengthInches, WidthInches, ThicknessInches, WastePercent, CreatedAtUtc, UpdatedAtUtc) VALUES ('{recipeId}', '{variantId}', 'End', 18, 12, 1.25, 20, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())");
        await ExecuteAsync(connection, $"INSERT INTO LumberRecipeStrips (Id, LumberRecipeId, WoodSpeciesId, [Count], WidthInches, PricePerBoardFoot, CreatedAtUtc, UpdatedAtUtc) VALUES (NEWID(), '{recipeId}', '{woodId}', 6, 2, 7.5, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())");
        return (recipeId, woodId);
    }

    private static async Task<(string Name, int SortOrder, int Quantity, string Grain, decimal Length, decimal Width, decimal Thickness, decimal Waste)> ReadPartAsync(
        SqlConnection connection, Guid recipeId)
    {
        await using var command = new SqlCommand(
            $"SELECT Name, SortOrder, Quantity, Grain, LengthInches, WidthInches, ThicknessInches, WastePercent FROM LumberRecipeParts WHERE LumberRecipeId = '{recipeId}'",
            connection);
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetString(3), reader.GetDecimal(4), reader.GetDecimal(5), reader.GetDecimal(6), reader.GetDecimal(7));
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<T> ScalarAsync<T>(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}
