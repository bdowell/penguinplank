using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Persistence;

/// <summary>
/// Verifies, against real SQL Server and the actual migrations, that the Phase B reference data
/// is seeded once, is idempotent, preserves Owner edits, and seeds no stock or sales
/// (requirements 1.10, 3.1, 17.7, 17.8).
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class PhaseBReferenceDataSeedTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public PhaseBReferenceDataSeedTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Migrate_Always_SeedsWorkshopAndQuarantineLocationsAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();

        Location workshop = await context.Locations.SingleAsync(l => l.Id == PhaseBReferenceData.WorkshopLocationId);
        Location quarantine = await context.Locations.SingleAsync(l => l.Id == PhaseBReferenceData.QuarantineLocationId);

        Assert.Equal(LocationType.Workshop, workshop.Type);
        Assert.Equal(PhaseBReferenceData.WorkshopLocationCode, workshop.LocationCode);
        Assert.Equal(LocationType.Quarantine, quarantine.Type);
        Assert.Equal(PhaseBReferenceData.QuarantineLocationCode, quarantine.LocationCode);
    }

    [Fact]
    public async Task Migrate_Always_SeedsDefaultBoardWorkflowWithOrderedStagesAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();

        List<string> stageNames = await context.WorkflowStages
            .Where(s => s.ProductionWorkflowId == PhaseBReferenceData.DefaultBoardWorkflowId)
            .OrderBy(s => s.SequenceOrder)
            .Select(s => s.Name)
            .ToListAsync();

        Assert.Equal(PhaseBReferenceData.DefaultBoardStageNames, stageNames);
    }

    [Fact]
    public async Task SeedSql_RunTwice_LeavesExactlyOneCopyAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();

        await context.Database.ExecuteSqlRawAsync(PhaseBReferenceData.BuildSeedSql());
        await context.Database.ExecuteSqlRawAsync(PhaseBReferenceData.BuildSeedSql());

        Assert.Equal(1, await context.Locations.CountAsync(l => l.Type == LocationType.Workshop));
        Assert.Equal(1, await context.Locations.CountAsync(l => l.Type == LocationType.Quarantine));
        Assert.Equal(1, await context.ProductionWorkflows.CountAsync(w => w.Id == PhaseBReferenceData.DefaultBoardWorkflowId));
        Assert.Equal(
            PhaseBReferenceData.DefaultBoardStageNames.Count,
            await context.WorkflowStages.CountAsync(s => s.ProductionWorkflowId == PhaseBReferenceData.DefaultBoardWorkflowId));
    }

    [Fact]
    public async Task SeedSql_AfterOwnerEdits_DoesNotOverwriteOrReAddAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();

        // Roll back at the end so the shared database keeps its seeded state for other tests.
        await using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction =
            await context.Database.BeginTransactionAsync();
        await context.Database.ExecuteSqlRawAsync(
            "UPDATE [Locations] SET [Name] = N'Renamed workshop' WHERE [Id] = {0}",
            PhaseBReferenceData.WorkshopLocationId);
        await context.Database.ExecuteSqlRawAsync(
            "DELETE FROM [WorkflowStages] WHERE [ProductionWorkflowId] = {0} AND [Name] = N'Oiling'",
            PhaseBReferenceData.DefaultBoardWorkflowId);

        await context.Database.ExecuteSqlRawAsync(PhaseBReferenceData.BuildSeedSql());

        string workshopName = await context.Locations
            .Where(l => l.Id == PhaseBReferenceData.WorkshopLocationId)
            .Select(l => l.Name)
            .SingleAsync();
        bool oilingRestored = await context.WorkflowStages
            .AnyAsync(s => s.ProductionWorkflowId == PhaseBReferenceData.DefaultBoardWorkflowId && s.Name == "Oiling");

        await transaction.RollbackAsync();

        Assert.Equal("Renamed workshop", workshopName);
        Assert.False(oilingRestored);
    }

    [Fact]
    public async Task Migrate_Always_SeedsNoStockOrSalesAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();

        Assert.Equal(0, await context.InventoryBalances.CountAsync());
        Assert.Equal(0, await context.InventoryMovements.CountAsync());
        Assert.Equal(0, await context.Sales.CountAsync());
    }
}
