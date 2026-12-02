using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for the Phase B additive markets schema (requirements 8.2, 17.1, 17.4,
/// 17.5, 17.6, 17.9), run against real SQL Server using the committed migrations.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class MarketsSchemaTests
{
    // SQL Server error 547 = foreign-key or check constraint conflict.
    private const int ConstraintConflictErrorNumber = 547;

    private readonly SqlServerDatabaseFixture _fixture;

    public MarketsSchemaTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task SaveChangesAsync_EventEndingBeforeStart_ViolatesDateRangeCheckAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        DateTimeOffset start = new(2026, 6, 10, 0, 0, 0, TimeSpan.Zero);
        context.Events.Add(NewEvent(start, start.AddDays(-1)));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "CK_Events_DateRange"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task SaveChangesAsync_EventEndingOnOrAfterStart_IsAcceptedAsync(int daysAfterStart)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        DateTimeOffset start = new(2026, 6, 10, 0, 0, 0, TimeSpan.Zero);
        Event marketEvent = NewEvent(start, start.AddDays(daysAfterStart));
        context.Events.Add(marketEvent);

        await context.SaveChangesAsync();

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.True(await verify.Events.AnyAsync(e => e.Id == marketEvent.Id));
    }

    [Theory]
    [InlineData(0, "CK_EventPackingItems_PlannedQuantity")]
    [InlineData(-1, "CK_EventPackingItems_PlannedQuantity")]
    public async Task SaveChangesAsync_NonPositivePlannedQuantity_ViolatesCheckAsync(int planned, string constraint)
    {
        Guid eventId = await SeedEventAsync();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.EventPackingItems.Add(NewPackingItem(eventId, planned, actual: 0, allocationId: null));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, constraint));
    }

    [Fact]
    public async Task SaveChangesAsync_NegativePackedQuantity_ViolatesCheckAsync()
    {
        Guid eventId = await SeedEventAsync();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.EventPackingItems.Add(NewPackingItem(eventId, planned: 3, actual: -1, allocationId: null));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "CK_EventPackingItems_ActualQuantity"));
    }

    [Fact]
    public async Task SaveChangesAsync_PositivePlannedAndZeroPacked_IsAcceptedAsync()
    {
        Guid eventId = await SeedEventAsync();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        EventPackingItem item = NewPackingItem(eventId, planned: 1, actual: 0, allocationId: null);
        context.EventPackingItems.Add(item);

        await context.SaveChangesAsync();

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.True(await verify.EventPackingItems.AnyAsync(i => i.Id == item.Id));
    }

    [Fact]
    public async Task SaveChangesAsync_PackingItemWithExistingAllocation_RoundTripsAllocationIdAsync()
    {
        Guid eventId = await SeedEventAsync();
        Guid allocationId = await SeedAllocationAsync(eventId);
        Guid packingItemId = Guid.NewGuid();
        await using (PenguinPlankDbContext seed = _fixture.CreateContext())
        {
            seed.EventPackingItems.Add(NewPackingItem(eventId, planned: 2, actual: 0, allocationId, packingItemId));
            await seed.SaveChangesAsync();
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        EventPackingItem stored = await verify.EventPackingItems.SingleAsync(i => i.Id == packingItemId);

        Assert.Equal(allocationId, stored.AllocationId);
    }

    [Fact]
    public async Task SaveChangesAsync_PackingItemWithMissingAllocation_ViolatesForeignKeyAsync()
    {
        Guid eventId = await SeedEventAsync();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.EventPackingItems.Add(NewPackingItem(eventId, planned: 2, actual: 0, allocationId: Guid.NewGuid()));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "FK_EventPackingItems_InventoryAllocations_AllocationId"));
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteAllocationReferencedByPackingItem_IsRestrictedAsync()
    {
        Guid eventId = await SeedEventAsync();
        Guid allocationId = await SeedAllocationAsync(eventId);
        await using (PenguinPlankDbContext seed = _fixture.CreateContext())
        {
            seed.EventPackingItems.Add(NewPackingItem(eventId, planned: 2, actual: 0, allocationId));
            await seed.SaveChangesAsync();
        }

        await using PenguinPlankDbContext deleteContext = _fixture.CreateContext();
        InventoryAllocation allocation =
            await deleteContext.InventoryAllocations.SingleAsync(a => a.Id == allocationId);
        deleteContext.InventoryAllocations.Remove(allocation);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => deleteContext.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "FK_EventPackingItems_InventoryAllocations_AllocationId"));

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.True(await verify.InventoryAllocations.AnyAsync(a => a.Id == allocationId));
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteEventWithPackingItem_IsRestrictedAsync()
    {
        Guid eventId = await SeedEventAsync();
        await using (PenguinPlankDbContext seed = _fixture.CreateContext())
        {
            seed.EventPackingItems.Add(NewPackingItem(eventId, planned: 2, actual: 0, allocationId: null));
            await seed.SaveChangesAsync();
        }

        await using PenguinPlankDbContext deleteContext = _fixture.CreateContext();
        Event marketEvent = await deleteContext.Events.SingleAsync(e => e.Id == eventId);
        deleteContext.Events.Remove(marketEvent);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => deleteContext.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "FK_EventPackingItems_Events_EventId"));
    }

    [Fact]
    public async Task Migrations_EventStartDateIndex_ExistsAsync()
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();

        const string sql = """
            SELECT c.name
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(N'Events') AND i.name = N'IX_Events_StartDate'
            ORDER BY ic.key_ordinal
            """;

        await using SqlCommand command = new(sql, connection);
        List<string> columns = [];
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(0));
        }

        Assert.Equal(["StartDate"], columns);
    }

    [Fact]
    public async Task Migrations_MarketsAndAllocationForeignKeys_NeverCascadeDeleteAsync()
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();

        const string sql = """
            SELECT COUNT(*)
            FROM sys.foreign_keys
            WHERE delete_referential_action <> 0
              AND (OBJECT_NAME(parent_object_id) IN (N'EventPackingItems', N'InventoryAllocations', N'Events')
                   OR OBJECT_NAME(referenced_object_id) IN (N'InventoryAllocations', N'Events'))
            """;

        await using SqlCommand command = new(sql, connection);
        object? cascadeCount = await command.ExecuteScalarAsync();

        Assert.Equal(0, Convert.ToInt32(cascadeCount, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static Event NewEvent(DateTimeOffset start, DateTimeOffset end) => new()
    {
        Id = Guid.NewGuid(),
        Name = $"Market-{Guid.NewGuid():N}",
        StartDate = start,
        EndDate = end,
    };

    private static EventPackingItem NewPackingItem(
        Guid eventId,
        int planned,
        int actual,
        Guid? allocationId,
        Guid? id = null) => new()
        {
            Id = id ?? Guid.NewGuid(),
            EventId = eventId,
            ReferenceType = "Product",
            PlannedQuantity = planned,
            ActualQuantity = actual,
            AllocationId = allocationId,
        };

    private async Task<Guid> SeedEventAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        DateTimeOffset start = new(2026, 6, 10, 0, 0, 0, TimeSpan.Zero);
        Event marketEvent = NewEvent(start, start.AddDays(1));
        context.Events.Add(marketEvent);
        await context.SaveChangesAsync();
        return marketEvent.Id;
    }

    private async Task<Guid> SeedAllocationAsync(Guid eventId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        InventoryAllocation allocation = new()
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            VariantId = Guid.NewGuid(),
            AllocatedQuantity = 5,
        };
        context.InventoryAllocations.Add(allocation);
        await context.SaveChangesAsync();
        return allocation.Id;
    }

    private static bool IsConstraintViolation(DbUpdateException exception, string constraintName) =>
        exception.InnerException is SqlException sql
        && sql.Errors.Cast<SqlError>().Any(e =>
            e.Number == ConstraintConflictErrorNumber
            && e.Message.Contains(constraintName, StringComparison.Ordinal));
}
