using IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests (task 3.3) proving the database itself rejects forbidden stock-ledger writes
/// (requirements 1.4, 1.5, 17.2, 17.3, 17.4) against real SQL Server built from the actual migrations.
/// The unique active Sold disposition per piece (requirement 17.3) is asserted by
/// <c>SalesSchemaTests.SaveChangesAsync_ConcurrentSoldDispositionOnSamePiece_RejectsStaleWriterAsync</c>,
/// because the schema enforces it with the piece row version rather than a unique index.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class InventoryLedgerSchemaTests
{
    // SQL Server error 547 = foreign-key or check constraint conflict.
    private const int ConstraintConflictErrorNumber = 547;
    // SQL Server errors 2601 and 2627 = unique index or unique constraint violation.
    private static readonly int[] s_duplicateKeyErrorNumbers = [2601, 2627];
    private readonly SqlServerDatabaseFixture _fixture;
    private readonly LedgerTestData _data;

    public InventoryLedgerSchemaTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
        _data = new LedgerTestData(fixture.CreateContext);
    }

    [Fact]
    public async Task SaveChangesAsync_NegativeBalanceQuantity_ViolatesCheckAsync()
    {
        Guid location = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.InventoryBalances.Add(NewBalance(variant, location, quantity: -1));

        DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsCheckViolation(exception, "CK_InventoryBalances_Quantity"));
    }

    [Fact]
    public async Task SaveChangesAsync_ZeroBalanceQuantity_IsAcceptedAsync()
    {
        Guid location = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);

        await _data.InsertBalanceAsync(variant, location, quantity: 0);

        Assert.Equal(0, await _data.ReadQuantityAsync(variant, location));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task SaveChangesAsync_NonPositiveMovementLineQuantity_ViolatesCheckAsync(int quantity)
    {
        Guid location = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var movement = new InventoryMovement
        {
            Id = Guid.NewGuid(),
            MovementType = "Receipt",
            MovementDate = DateTimeOffset.UnixEpoch,
            DestinationLocationId = location,
        };
        context.InventoryMovements.Add(movement);
        context.InventoryMovementLines.Add(new InventoryMovementLine
        {
            Id = Guid.NewGuid(),
            InventoryMovementId = movement.Id,
            VariantId = variant,
            Quantity = quantity,
        });

        DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsCheckViolation(exception, "CK_InventoryMovementLines_Quantity"));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.InventoryMovements.AnyAsync(m => m.Id == movement.Id));
    }

    [Fact]
    public async Task SaveChangesAsync_DuplicateVariantLocationBalance_ViolatesUniqueIndexAsync()
    {
        Guid location = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        await _data.InsertBalanceAsync(variant, location, quantity: 1);
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.InventoryBalances.Add(NewBalance(variant, location, quantity: 2));

        DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsDuplicateKeyViolation(exception, "IX_InventoryBalances_VariantId_LocationId"));
        Assert.Equal(1, await _data.ReadQuantityAsync(variant, location));
    }

    [Fact]
    public async Task SaveChangesAsync_DuplicateLocationCode_ViolatesUniqueIndexAsync()
    {
        string code = $"LOC-{Guid.NewGuid():N}";
        await _data.InsertLocationAsync(code);
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.Locations.Add(new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = code,
            Name = "Duplicate",
            Type = LocationType.Workshop,
        });

        DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsDuplicateKeyViolation(exception, "IX_Locations_LocationCode"));
    }

    [Fact]
    public async Task SaveChangesAsync_SecondEventLocationForSameEvent_ViolatesFilteredUniqueIndexAsync()
    {
        Guid eventId = await SeedEventAsync();
        await SeedEventLocationAsync(eventId);
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.Locations.Add(NewEventLocation(eventId));

        DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsDuplicateKeyViolation(exception, "UX_Locations_EventId_Event"));
    }

    [Fact]
    public async Task SaveChangesAsync_EventLocationsForDifferentEvents_AreAcceptedAsync()
    {
        Guid first = await SeedEventAsync();
        Guid second = await SeedEventAsync();

        await SeedEventLocationAsync(first);
        await SeedEventLocationAsync(second);

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(2, await verify.Locations.CountAsync(l => l.EventId == first || l.EventId == second));
    }

    [Theory]
    [InlineData("UPDATE InventoryMovements SET Reason = N'edited' WHERE Id = @id", true)]
    [InlineData("DELETE FROM InventoryMovements WHERE Id = @id", true)]
    [InlineData("UPDATE InventoryMovementLines SET Quantity = 99 WHERE Id = @id", false)]
    [InlineData("DELETE FROM InventoryMovementLines WHERE Id = @id", false)]
    public async Task ExecuteNonQueryAsync_UpdateOrDeleteOfLedgerRow_IsRejectedAndRowUnchangedAsync(string statement, bool targetsMovement)
    {
        Guid location = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        (Guid movementId, Guid lineId) = await _data.InsertMovementAsync(variant, location, quantity: 3);

        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(statement, targetsMovement ? movementId : lineId));

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        InventoryMovement movement = await verify.InventoryMovements.AsNoTracking().SingleAsync(m => m.Id == movementId);
        InventoryMovementLine line = await verify.InventoryMovementLines.AsNoTracking().SingleAsync(l => l.Id == lineId);
        Assert.Null(movement.Reason);
        Assert.Equal(3, line.Quantity);
    }

    [Fact]
    public async Task SaveChangesAsync_EditOrRemoveLedgerRowThroughEf_IsRejectedAsync()
    {
        Guid location = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        (Guid movementId, Guid lineId) = await _data.InsertMovementAsync(variant, location, quantity: 2);

        await using (PenguinPlankDbContext edit = _fixture.CreateContext())
        {
            InventoryMovementLine line = await edit.InventoryMovementLines.SingleAsync(l => l.Id == lineId);
            line.Quantity = 5;
            await Assert.ThrowsAsync<DbUpdateException>(() => edit.SaveChangesAsync());
        }

        await using (PenguinPlankDbContext remove = _fixture.CreateContext())
        {
            remove.InventoryMovements.Remove(await remove.InventoryMovements.SingleAsync(m => m.Id == movementId));
            remove.InventoryMovementLines.Remove(await remove.InventoryMovementLines.SingleAsync(l => l.Id == lineId));
            await Assert.ThrowsAsync<DbUpdateException>(() => remove.SaveChangesAsync());
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(2, (await verify.InventoryMovementLines.AsNoTracking().SingleAsync(l => l.Id == lineId)).Quantity);
        Assert.True(await verify.InventoryMovements.AnyAsync(m => m.Id == movementId));
    }

    [Fact]
    public async Task ExecuteNonQueryAsync_DeleteLocationHoldingBalance_IsRejectedWithoutCascadeAsync()
    {
        Guid location = await _data.InsertLocationAsync();
        Guid variant = await _data.InsertVariantAsync(TrackingMode.Quantity);
        await _data.InsertBalanceAsync(variant, location, quantity: 4);

        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync("DELETE FROM Locations WHERE Id = @id", location));

        Assert.Equal(4, await _data.ReadQuantityAsync(variant, location));
    }
    [Fact]
    public async Task Migrations_LedgerForeignKeys_NeverCascadeDeleteAsync()
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();
        const string sql = """
            SELECT COUNT(*)
            FROM sys.foreign_keys
            WHERE delete_referential_action <> 0
              AND (OBJECT_NAME(parent_object_id) IN (N'InventoryMovements', N'InventoryMovementLines', N'InventoryBalances')
                   OR OBJECT_NAME(referenced_object_id) IN (N'InventoryMovements', N'InventoryMovementLines', N'InventoryBalances'))
            """;
        await using SqlCommand command = new(sql, connection);

        object? cascadeCount = await command.ExecuteScalarAsync();

        Assert.Equal(0, Convert.ToInt32(cascadeCount, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static InventoryBalance NewBalance(Guid variantId, Guid locationId, int quantity) => new()
    {
        Id = Guid.NewGuid(),
        VariantId = variantId,
        LocationId = locationId,
        Quantity = quantity,
    };

    private static Location NewEventLocation(Guid eventId) => new()
    {
        Id = Guid.NewGuid(),
        LocationCode = $"EVT-{Guid.NewGuid():N}",
        Name = "Event location",
        Type = LocationType.Event,
        EventId = eventId,
    };

    private static bool IsCheckViolation(DbUpdateException exception, string constraintName) =>
        exception.InnerException is SqlException sql
        && sql.Errors.Cast<SqlError>().Any(e =>
            e.Number == ConstraintConflictErrorNumber
            && e.Message.Contains(constraintName, StringComparison.Ordinal));

    private static bool IsDuplicateKeyViolation(DbUpdateException exception, string indexName) =>
        exception.InnerException is SqlException sql
        && sql.Errors.Cast<SqlError>().Any(e =>
            s_duplicateKeyErrorNumbers.Contains(e.Number)
            && e.Message.Contains(indexName, StringComparison.Ordinal));

    private async Task ExecuteAsync(string statement, Guid id)
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new(statement, connection);
        command.Parameters.AddWithValue("@id", id);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<Guid> SeedEventAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var marketEvent = new Event
        {
            Id = Guid.NewGuid(),
            Name = $"Market-{Guid.NewGuid():N}",
            StartDate = new DateTimeOffset(2026, 6, 10, 0, 0, 0, TimeSpan.Zero),
            EndDate = new DateTimeOffset(2026, 6, 11, 0, 0, 0, TimeSpan.Zero),
        };
        context.Events.Add(marketEvent);
        await context.SaveChangesAsync();
        return marketEvent.Id;
    }

    private async Task SeedEventLocationAsync(Guid eventId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.Locations.Add(NewEventLocation(eventId));
        await context.SaveChangesAsync();
    }
}
