using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for the Phase B <c>EventReconciliationLines</c> table (requirements 12.7,
/// 17.1, 17.4), run against real SQL Server using the committed migrations.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class EventReconciliationLineSchemaTests : IAsyncLifetime
{
    // SQL Server error 547 = foreign-key or check constraint conflict.
    private const int ConstraintConflictErrorNumber = 547;

    // SQL Server error 2601 = duplicate key row; 2627 = unique constraint/PK violation.
    private const int DuplicateKeyIndexErrorNumber = 2601;
    private const int DuplicateKeyConstraintErrorNumber = 2627;

    private readonly SqlServerDatabaseFixture _fixture;

    public EventReconciliationLineSchemaTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // The database is shared across the collection, so remove every row this class created.
    public Task DisposeAsync() => ExecuteAsync("""
        DELETE FROM EventReconciliationLines;
        DELETE FROM EventReconciliations;
        """);

    [Fact]
    public async Task SaveChangesAsync_CountedAndResolvedLine_RoundTripsAllFieldsAsync()
    {
        (Guid reconciliationId, Guid variantId) = await SeedParentsAsync();
        Guid resolver = Guid.NewGuid();
        EventReconciliationLine line = NewLine(reconciliationId, variantId);
        line.OpeningQuantity = 10;
        line.ReceiptsQuantity = 2;
        line.TransfersInQuantity = 3;
        line.RestockedReturnsQuantity = 1;
        line.SalesQuantity = -4;
        line.TransfersOutQuantity = -1;
        line.DonationsQuantity = -1;
        line.DamageQuantity = -1;
        line.CorrectionsQuantity = -2;
        line.ExpectedEndingQuantity = 6;
        line.CountedQuantity = 5;
        line.Variance = -1;
        line.VarianceResolutionReason = "Customer walked off with a display piece";
        line.VarianceResolvedBy = resolver;
        await SaveAsync(line);

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        EventReconciliationLine stored = await verify.EventReconciliationLines.SingleAsync(l => l.Id == line.Id);

        Assert.Equal(
            (10, 2, 3, 1, -4, -1, -1, -1, -2, 6, 5, -1, "Customer walked off with a display piece", resolver),
            (stored.OpeningQuantity, stored.ReceiptsQuantity, stored.TransfersInQuantity, stored.RestockedReturnsQuantity,
                stored.SalesQuantity, stored.TransfersOutQuantity, stored.DonationsQuantity, stored.DamageQuantity,
                stored.CorrectionsQuantity, stored.ExpectedEndingQuantity, stored.CountedQuantity, stored.Variance,
                stored.VarianceResolutionReason, stored.VarianceResolvedBy));
        Assert.Equal(reconciliationId, stored.EventReconciliationId);
        Assert.NotEmpty(stored.RowVersion);
    }

    [Fact]
    public async Task SaveChangesAsync_UncountedLine_StoresNullCountAndVarianceAsync()
    {
        (Guid reconciliationId, Guid variantId) = await SeedParentsAsync();
        EventReconciliationLine line = NewLine(reconciliationId, variantId);
        await SaveAsync(line);

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        EventReconciliationLine stored = await verify.EventReconciliationLines.SingleAsync(l => l.Id == line.Id);

        Assert.Null(stored.CountedQuantity);
        Assert.Null(stored.Variance);
        Assert.Null(stored.VarianceResolutionReason);
        Assert.Null(stored.VarianceResolvedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_SecondLineForSameReconciliationAndVariant_ViolatesUniqueIndexAsync()
    {
        (Guid reconciliationId, Guid variantId) = await SeedParentsAsync();
        await SaveAsync(NewLine(reconciliationId, variantId));
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.EventReconciliationLines.Add(NewLine(reconciliationId, variantId));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsUniqueViolation(exception));
    }

    [Fact]
    public async Task SaveChangesAsync_SameVariantOnDifferentReconciliations_IsAcceptedAsync()
    {
        (Guid firstId, Guid variantId) = await SeedParentsAsync();
        (Guid secondId, _) = await SeedParentsAsync(variantId);

        await SaveAsync(NewLine(firstId, variantId));
        await SaveAsync(NewLine(secondId, variantId));
    }

    [Fact]
    public async Task SaveChangesAsync_MissingReconciliation_ViolatesForeignKeyAsync()
    {
        (_, Guid variantId) = await SeedParentsAsync();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.EventReconciliationLines.Add(NewLine(Guid.NewGuid(), variantId));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(
            exception,
            "FK_EventReconciliationLines_EventReconciliations_EventReconciliationId"));
    }

    [Fact]
    public async Task SaveChangesAsync_MissingVariant_ViolatesForeignKeyAsync()
    {
        (Guid reconciliationId, _) = await SeedParentsAsync();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.EventReconciliationLines.Add(NewLine(reconciliationId, Guid.NewGuid()));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "FK_EventReconciliationLines_ProductVariants_VariantId"));
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteReconciliationWithLine_IsRestrictedAsync()
    {
        (Guid reconciliationId, Guid variantId) = await SeedParentsAsync();
        await SaveAsync(NewLine(reconciliationId, variantId));
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        EventReconciliation reconciliation =
            await context.EventReconciliations.SingleAsync(r => r.Id == reconciliationId);
        context.EventReconciliations.Remove(reconciliation);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(
            exception,
            "FK_EventReconciliationLines_EventReconciliations_EventReconciliationId"));
    }

    [Fact]
    public async Task SaveChangesAsync_NegativeCountedQuantity_ViolatesCheckAsync()
    {
        (Guid reconciliationId, Guid variantId) = await SeedParentsAsync();
        EventReconciliationLine line = NewLine(reconciliationId, variantId);
        line.CountedQuantity = -1;
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.EventReconciliationLines.Add(line);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "CK_EventReconciliationLines_CountedQuantity"));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task SaveChangesAsync_ResolutionReasonWithoutResolverOrReverse_ViolatesCheckAsync(
        bool hasReason,
        bool hasResolver)
    {
        (Guid reconciliationId, Guid variantId) = await SeedParentsAsync();
        EventReconciliationLine line = NewLine(reconciliationId, variantId);
        line.VarianceResolutionReason = hasReason ? "Recount agreed" : null;
        line.VarianceResolvedBy = hasResolver ? Guid.NewGuid() : null;
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.EventReconciliationLines.Add(line);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "CK_EventReconciliationLines_ResolutionPair"));
    }

    [Fact]
    public async Task SaveChangesAsync_ConcurrentCountOfSameLine_RejectsStaleWriterAsync()
    {
        (Guid reconciliationId, Guid variantId) = await SeedParentsAsync();
        EventReconciliationLine line = NewLine(reconciliationId, variantId);
        await SaveAsync(line);
        await using PenguinPlankDbContext first = _fixture.CreateContext();
        await using PenguinPlankDbContext second = _fixture.CreateContext();
        EventReconciliationLine firstLine = await first.EventReconciliationLines.SingleAsync(l => l.Id == line.Id);
        EventReconciliationLine secondLine = await second.EventReconciliationLines.SingleAsync(l => l.Id == line.Id);
        firstLine.CountedQuantity = 3;
        secondLine.CountedQuantity = 4;

        await first.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Migrations_EventReconciliationLineForeignKeys_NeverCascadeDeleteAsync()
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();

        const string sql = """
            SELECT COUNT(*)
            FROM sys.foreign_keys
            WHERE parent_object_id = OBJECT_ID(N'EventReconciliationLines')
              AND delete_referential_action <> 0
            """;

        await using SqlCommand command = new(sql, connection);
        object? cascadeCount = await command.ExecuteScalarAsync();

        Assert.Equal(0, Convert.ToInt32(cascadeCount, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static EventReconciliationLine NewLine(Guid reconciliationId, Guid variantId) => new()
    {
        Id = Guid.NewGuid(),
        EventReconciliationId = reconciliationId,
        VariantId = variantId,
    };

    private async Task SaveAsync(EventReconciliationLine line)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.EventReconciliationLines.Add(line);
        await context.SaveChangesAsync();
    }

    // Seeds a reconciliation and either a new variant or the supplied existing one.
    private async Task<(Guid ReconciliationId, Guid VariantId)> SeedParentsAsync(Guid? existingVariantId = null)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        Guid variantId;
        if (existingVariantId is { } existing)
        {
            variantId = existing;
        }
        else
        {
            Product product = new()
            {
                Id = Guid.NewGuid(),
                Name = $"Product-{Guid.NewGuid():N}",
                PublicationState = PublicationState.Draft,
                ActiveFlag = true,
            };
            ProductVariant variant = new()
            {
                Id = Guid.NewGuid(),
                ProductId = product.Id,
                Sku = $"SKU-{Guid.NewGuid():N}",
                TrackingMode = TrackingMode.Quantity,
                UnitOfMeasure = "each",
            };
            context.Products.Add(product);
            context.ProductVariants.Add(variant);
            variantId = variant.Id;
        }

        EventReconciliation reconciliation = new() { Id = Guid.NewGuid(), EventId = Guid.NewGuid() };
        context.EventReconciliations.Add(reconciliation);
        await context.SaveChangesAsync();
        return (reconciliation.Id, variantId);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static bool IsConstraintViolation(DbUpdateException exception, string constraintName) =>
        exception.InnerException is SqlException sql
        && sql.Errors.Cast<SqlError>().Any(e =>
            e.Number == ConstraintConflictErrorNumber
            && e.Message.Contains(constraintName, StringComparison.Ordinal));

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sql
        && sql.Errors.Cast<SqlError>().Any(e =>
            e.Number is DuplicateKeyIndexErrorNumber or DuplicateKeyConstraintErrorNumber);
}
