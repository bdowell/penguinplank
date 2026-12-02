using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for the Phase B additive sales schema (requirements 9.2, 9.13, 10.1, 10.8,
/// 17.1, 17.3, 17.4), run against real SQL Server using the committed migrations.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class SalesSchemaTests : IAsyncLifetime
{
    // SQL Server error 547 = foreign-key or check constraint conflict.
    private const int ConstraintConflictErrorNumber = 547;

    // SQL Server error 2601 = duplicate key row; 2627 = unique constraint/PK violation.
    private const int DuplicateKeyIndexErrorNumber = 2601;
    private const int DuplicateKeyConstraintErrorNumber = 2627;

    private readonly SqlServerDatabaseFixture _fixture;

    public SalesSchemaTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // The database is shared across the collection and other tests assert that no sales exist,
    // so remove every sales row this class created.
    public Task DisposeAsync() => ExecuteAsync("""
        UPDATE Sales SET ReversalOfSaleId = NULL;
        DELETE FROM SaleReturnLines;
        DELETE FROM SaleReturns;
        DELETE FROM SaleLines;
        DELETE FROM Sales;
        """);

    [Theory]
    [InlineData(PaymentMethod.Cash)]
    [InlineData(PaymentMethod.Card)]
    [InlineData(null)]
    public async Task SaveChangesAsync_AllowedPaymentMethod_RoundTripsAsync(PaymentMethod? method)
    {
        Sale sale = NewSale();
        sale.PaymentMethod = method;
        await SaveAsync(sale);

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Sale stored = await verify.Sales.SingleAsync(s => s.Id == sale.Id);

        Assert.Equal(method, stored.PaymentMethod);
    }

    [Fact]
    public async Task ExecuteSql_UnsupportedPaymentMethod_ViolatesCheckAsync()
    {
        Guid saleId = await SeedSaleAsync();

        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(
            "UPDATE Sales SET PaymentMethod = N'Check' WHERE Id = @id",
            new SqlParameter("@id", saleId)));

        Assert.True(IsConstraintViolation(exception, "CK_Sales_PaymentMethod"));
    }

    [Fact]
    public async Task SaveChangesAsync_UnknownCostSnapshot_StoresNullNotZeroAsync()
    {
        Sale sale = NewSale();
        sale.CostSnapshot = null;
        Guid lineId = Guid.NewGuid();
        await SaveAsync(sale);
        await using (PenguinPlankDbContext seed = _fixture.CreateContext())
        {
            seed.SaleLines.Add(NewLine(sale.Id, lineId, pieceId: null));
            await seed.SaveChangesAsync();
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Sale storedSale = await verify.Sales.SingleAsync(s => s.Id == sale.Id);
        SaleLine storedLine = await verify.SaleLines.SingleAsync(l => l.Id == lineId);

        Assert.Null(storedSale.CostSnapshot);
        Assert.Null(storedLine.CostSnapshot);
    }

    [Theory]
    [InlineData("Restock")]
    [InlineData("Quarantine")]
    [InlineData("Scrap")]
    public async Task SaveChangesAsync_AllowedReturnDisposition_IsAcceptedAsync(string disposition)
    {
        Guid returnId = await SeedReturnAsync();
        Guid lineId = Guid.NewGuid();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.SaleReturnLines.Add(NewReturnLine(returnId, lineId, disposition));

        await context.SaveChangesAsync();

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        SaleReturnLine stored = await verify.SaleReturnLines.SingleAsync(l => l.Id == lineId);
        Assert.Equal(disposition, stored.RestockDisposition);
    }

    [Theory]
    [InlineData("Restocked")]
    [InlineData("")]
    public async Task SaveChangesAsync_UnsupportedReturnDisposition_ViolatesCheckAsync(string disposition)
    {
        Guid returnId = await SeedReturnAsync();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.SaleReturnLines.Add(NewReturnLine(returnId, Guid.NewGuid(), disposition));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "CK_SaleReturnLines_RestockDisposition"));
    }

    [Fact]
    public async Task SaveChangesAsync_ReversalOfExistingSale_RoundTripsLinkAsync()
    {
        Guid originalId = await SeedSaleAsync();
        Sale reversal = NewSale();
        reversal.ReversalOfSaleId = originalId;
        await SaveAsync(reversal);

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Sale stored = await verify.Sales.SingleAsync(s => s.Id == reversal.Id);

        Assert.Equal(originalId, stored.ReversalOfSaleId);
    }

    [Fact]
    public async Task SaveChangesAsync_ReversalOfMissingSale_ViolatesForeignKeyAsync()
    {
        Sale reversal = NewSale();
        reversal.ReversalOfSaleId = Guid.NewGuid();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.Sales.Add(reversal);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "FK_Sales_Sales_ReversalOfSaleId"));
    }

    [Fact]
    public async Task SaveChangesAsync_SecondReversalOfSameSale_ViolatesUniqueIndexAsync()
    {
        Guid originalId = await SeedSaleAsync();
        Sale first = NewSale();
        first.ReversalOfSaleId = originalId;
        await SaveAsync(first);
        Sale second = NewSale();
        second.ReversalOfSaleId = originalId;
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.Sales.Add(second);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsUniqueViolation(exception));
    }

    [Fact]
    public async Task SaveChangesAsync_ManySalesWithoutReversalLink_AreAcceptedAsync()
    {
        await SaveAsync(NewSale());
        await SaveAsync(NewSale());
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteReversedOriginalSale_IsRestrictedAsync()
    {
        Guid originalId = await SeedSaleAsync();
        Sale reversal = NewSale();
        reversal.ReversalOfSaleId = originalId;
        await SaveAsync(reversal);

        await using PenguinPlankDbContext deleteContext = _fixture.CreateContext();
        Sale original = await deleteContext.Sales.SingleAsync(s => s.Id == originalId);
        deleteContext.Sales.Remove(original);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => deleteContext.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "FK_Sales_Sales_ReversalOfSaleId"));
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteSaleWithLine_IsRestrictedAsync()
    {
        Guid saleId = await SeedSaleAsync();
        await using (PenguinPlankDbContext seed = _fixture.CreateContext())
        {
            seed.SaleLines.Add(NewLine(saleId, Guid.NewGuid(), pieceId: null));
            await seed.SaveChangesAsync();
        }

        await using PenguinPlankDbContext deleteContext = _fixture.CreateContext();
        Sale sale = await deleteContext.Sales.SingleAsync(s => s.Id == saleId);
        deleteContext.Sales.Remove(sale);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => deleteContext.SaveChangesAsync());

        Assert.True(IsConstraintViolation(exception, "FK_SaleLines_Sales_SaleId"));
    }

    [Theory]
    [InlineData("Sales", "IX_Sales_EventId", "EventId")]
    [InlineData("SaleLines", "IX_SaleLines_VariantId", "VariantId")]
    public async Task Migrations_SalesLookupIndex_ExistsAsync(string table, string index, string column)
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();

        const string sql = """
            SELECT c.name
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(@table) AND i.name = @index
            ORDER BY ic.key_ordinal
            """;

        await using SqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@table", table);
        command.Parameters.AddWithValue("@index", index);
        List<string> columns = [];
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(0));
        }

        Assert.Equal([column], columns);
    }

    [Fact]
    public async Task Migrations_SalesForeignKeys_NeverCascadeDeleteAsync()
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();

        const string sql = """
            SELECT COUNT(*)
            FROM sys.foreign_keys
            WHERE delete_referential_action <> 0
              AND (OBJECT_NAME(parent_object_id) IN (N'Sales', N'SaleLines', N'SaleReturns', N'SaleReturnLines')
                   OR OBJECT_NAME(referenced_object_id) IN (N'Sales', N'SaleLines', N'SaleReturns', N'SaleReturnLines'))
            """;

        await using SqlCommand command = new(sql, connection);
        object? cascadeCount = await command.ExecuteScalarAsync();

        Assert.Equal(0, Convert.ToInt32(cascadeCount, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Migrations_NoOpSoldPieceIndex_IsRemovedAsync()
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();

        await using SqlCommand command = new(
            "SELECT COUNT(*) FROM sys.indexes WHERE object_id = OBJECT_ID(N'ProductPieces') AND name = N'UX_ProductPieces_Sold'",
            connection);
        object? count = await command.ExecuteScalarAsync();

        Assert.Equal(0, Convert.ToInt32(count, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task SaveChangesAsync_ConcurrentSoldDispositionOnSamePiece_RejectsStaleWriterAsync()
    {
        Guid pieceId = await SeedPieceAsync();
        await using PenguinPlankDbContext first = _fixture.CreateContext();
        await using PenguinPlankDbContext second = _fixture.CreateContext();
        ProductPiece firstPiece = await first.ProductPieces.SingleAsync(p => p.Id == pieceId);
        ProductPiece secondPiece = await second.ProductPieces.SingleAsync(p => p.Id == pieceId);
        firstPiece.SaleDisposition = SaleDisposition.Sold;
        secondPiece.SaleDisposition = SaleDisposition.Sold;

        await first.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task SaveChangesAsync_PieceSoldReturnedAndResold_IsAcceptedAsync()
    {
        Guid pieceId = await SeedPieceAsync();
        foreach (SaleDisposition next in new[] { SaleDisposition.Sold, SaleDisposition.Returned, SaleDisposition.Sold })
        {
            await using PenguinPlankDbContext context = _fixture.CreateContext();
            ProductPiece piece = await context.ProductPieces.SingleAsync(p => p.Id == pieceId);
            piece.SaleDisposition = next;
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.SingleAsync(p => p.Id == pieceId);
        Assert.Equal(SaleDisposition.Sold, stored.SaleDisposition);
    }

    private static Sale NewSale() => new()
    {
        Id = Guid.NewGuid(),
        Channel = "Event",
        SaleDate = new DateTimeOffset(2026, 6, 10, 0, 0, 0, TimeSpan.Zero),
    };

    private static SaleLine NewLine(Guid saleId, Guid lineId, Guid? pieceId) => new()
    {
        Id = lineId,
        SaleId = saleId,
        VariantId = Guid.NewGuid(),
        PieceId = pieceId,
        Quantity = 1,
        UnitPrice = 10m,
    };

    private static SaleReturnLine NewReturnLine(Guid returnId, Guid lineId, string disposition) => new()
    {
        Id = lineId,
        SaleReturnId = returnId,
        OriginalSaleLineId = Guid.NewGuid(),
        Quantity = 1,
        RefundAmount = 10m,
        RestockDisposition = disposition,
    };

    private async Task SaveAsync(Sale sale)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.Sales.Add(sale);
        await context.SaveChangesAsync();
    }

    private async Task<Guid> SeedSaleAsync()
    {
        Sale sale = NewSale();
        await SaveAsync(sale);
        return sale.Id;
    }

    private async Task<Guid> SeedReturnAsync()
    {
        Guid saleId = await SeedSaleAsync();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        SaleReturn saleReturn = new()
        {
            Id = Guid.NewGuid(),
            SaleId = saleId,
            ReturnDate = new DateTimeOffset(2026, 6, 11, 0, 0, 0, TimeSpan.Zero),
        };
        context.SaleReturns.Add(saleReturn);
        await context.SaveChangesAsync();
        return saleReturn.Id;
    }

    private async Task<Guid> SeedPieceAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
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
            TrackingMode = TrackingMode.Serialized,
            UnitOfMeasure = "each",
        };
        ProductPiece piece = new()
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        context.ProductPieces.Add(piece);
        await context.SaveChangesAsync();
        return piece.Id;
    }

    private async Task ExecuteAsync(string sql, params SqlParameter[] parameters)
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync();
    }

    private static bool IsConstraintViolation(DbUpdateException exception, string constraintName) =>
        exception.InnerException is SqlException sql && IsConstraintViolation(sql, constraintName);

    private static bool IsConstraintViolation(SqlException exception, string constraintName) =>
        exception.Errors.Cast<SqlError>().Any(e =>
            e.Number == ConstraintConflictErrorNumber
            && e.Message.Contains(constraintName, StringComparison.Ordinal));

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sql
        && sql.Errors.Cast<SqlError>().Any(e =>
            e.Number is DuplicateKeyIndexErrorNumber or DuplicateKeyConstraintErrorNumber);
}
