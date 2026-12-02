using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for the Phase B additive production schema (requirements 4.4, 4.7, 5.11,
/// 17.1, 17.4, 17.6), run against real SQL Server using the committed migrations.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class ProductionSchemaTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public ProductionSchemaTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task SaveChangesAsync_SublotLineAndWaitUntilAndCompletionToken_RoundTripAsync()
    {
        DateTimeOffset waitUntil = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        Guid completionToken = Guid.NewGuid();
        (Guid batchId, Guid parentLineId, Guid sublotLineId) = await SeedBatchWithSublotAsync(waitUntil);

        await using (PenguinPlankDbContext update = _fixture.CreateContext())
        {
            ProductionBatch batch = await update.ProductionBatches.SingleAsync(b => b.Id == batchId);
            batch.IdempotencyCompletionToken = completionToken;
            await update.SaveChangesAsync();
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductionBatchLine sublot = await verify.ProductionBatchLines.SingleAsync(l => l.Id == sublotLineId);
        ProductionBatch stored = await verify.ProductionBatches.SingleAsync(b => b.Id == batchId);

        Assert.Equal(parentLineId, sublot.ParentBatchLineId);
        Assert.Equal(waitUntil, sublot.WaitUntilUtc);
        Assert.Equal(completionToken, stored.IdempotencyCompletionToken);
    }

    [Fact]
    public async Task SaveChangesAsync_SublotWithNonExistentParentLine_ViolatesForeignKeyAsync()
    {
        (Guid batchId, _, _) = await SeedBatchWithSublotAsync(waitUntil: null);

        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.ProductionBatchLines.Add(new ProductionBatchLine
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batchId,
            ParentBatchLineId = Guid.NewGuid(),
        });

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsForeignKeyViolation(exception));
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteParentLineWithSublot_IsRestrictedAsync()
    {
        (_, Guid parentLineId, Guid sublotLineId) = await SeedBatchWithSublotAsync(waitUntil: null);

        await using PenguinPlankDbContext deleteContext = _fixture.CreateContext();
        ProductionBatchLine parent =
            await deleteContext.ProductionBatchLines.SingleAsync(l => l.Id == parentLineId);
        deleteContext.ProductionBatchLines.Remove(parent);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => deleteContext.SaveChangesAsync());

        Assert.True(IsForeignKeyViolation(exception));

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.True(await verify.ProductionBatchLines.AnyAsync(l => l.Id == sublotLineId));
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteLineWithStageHistory_IsRestrictedAsync()
    {
        (_, Guid parentLineId, _) = await SeedBatchWithSublotAsync(waitUntil: null);
        Guid stageId = await SeedStageAsync();

        await using (PenguinPlankDbContext seed = _fixture.CreateContext())
        {
            seed.StageHistories.Add(new StageHistory
            {
                Id = Guid.NewGuid(),
                ProductionBatchLineId = parentLineId,
                WorkflowStageId = stageId,
                EnteredAtUtc = DateTimeOffset.UnixEpoch,
            });
            await seed.SaveChangesAsync();
        }

        await using PenguinPlankDbContext deleteContext = _fixture.CreateContext();
        ProductionBatchLine line =
            await deleteContext.ProductionBatchLines.SingleAsync(l => l.Id == parentLineId);
        deleteContext.ProductionBatchLines.Remove(line);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => deleteContext.SaveChangesAsync());

        Assert.True(IsForeignKeyViolation(exception));

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.True(await verify.StageHistories.AnyAsync(h => h.ProductionBatchLineId == parentLineId));
    }

    [Fact]
    public async Task Migrations_ProductionBatchLineStageIndex_ExistsWithExpectedColumnOrderAsync()
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();

        const string sql = """
            SELECT c.name
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(N'ProductionBatchLines')
              AND i.name = N'IX_ProductionBatchLines_CurrentStageId_ProductionBatchId'
            ORDER BY ic.key_ordinal
            """;

        await using SqlCommand command = new(sql, connection);
        List<string> columns = [];
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(0));
        }

        Assert.Equal(["CurrentStageId", "ProductionBatchId"], columns);
    }

    private async Task<(Guid BatchId, Guid ParentLineId, Guid SublotLineId)> SeedBatchWithSublotAsync(
        DateTimeOffset? waitUntil)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();

        ProductionWorkflow workflow = new() { Id = Guid.NewGuid(), Name = $"Workflow-{Guid.NewGuid():N}" };
        ProductionBatch batch = new()
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            VariantId = Guid.NewGuid(),
            PlannedQuantity = 10,
        };
        ProductionBatchLine parent = new() { Id = Guid.NewGuid(), ProductionBatchId = batch.Id, PlannedQuantity = 10 };
        ProductionBatchLine sublot = new()
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batch.Id,
            PlannedQuantity = 4,
            ParentBatchLineId = parent.Id,
            WaitUntilUtc = waitUntil,
        };

        context.ProductionWorkflows.Add(workflow);
        context.ProductionBatches.Add(batch);
        context.ProductionBatchLines.AddRange(parent, sublot);
        await context.SaveChangesAsync();

        return (batch.Id, parent.Id, sublot.Id);
    }

    private async Task<Guid> SeedStageAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();

        ProductionWorkflow workflow = new() { Id = Guid.NewGuid(), Name = $"Workflow-{Guid.NewGuid():N}" };
        WorkflowStage stage = new()
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            Name = "Drying",
            SequenceOrder = 1,
        };

        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.Add(stage);
        await context.SaveChangesAsync();

        return stage.Id;
    }

    // SQL Server error 547 = foreign-key constraint conflict (INSERT, DELETE, or UPDATE).
    private static bool IsForeignKeyViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sql
        && sql.Errors.Cast<SqlError>().Any(e => e.Number == 547);
}
