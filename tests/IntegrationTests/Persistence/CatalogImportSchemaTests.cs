using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for the relational constraints added by migration <c>AddCatalogImport</c>,
/// exercised against a real isolated SQL Server database (coding-standards §7; requirements 7.14,
/// 8.11, 9.6, 13.9).
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class CatalogImportSchemaTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public CatalogImportSchemaTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task SaveChangesAsync_SecondRunForSamePreview_ViolatesUniqueIndexAsync()
    {
        ImportPreview preview = await InsertPreviewAsync();

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.ImportRuns.Add(NewRun(preview, idempotencyKey: $"key-{Guid.NewGuid():N}"));
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext duplicate = _fixture.CreateContext();
        duplicate.ImportRuns.Add(NewRun(preview, idempotencyKey: $"key-{Guid.NewGuid():N}"));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());

        Assert.True(IsUniqueConstraintViolation(exception));
    }

    [Fact]
    public async Task SaveChangesAsync_DuplicateRunIdempotencyKey_ViolatesUniqueIndexAsync()
    {
        ImportPreview first = await InsertPreviewAsync();
        ImportPreview second = await InsertPreviewAsync();
        string key = $"key-{Guid.NewGuid():N}";

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.ImportRuns.Add(NewRun(first, key));
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext duplicate = _fixture.CreateContext();
        duplicate.ImportRuns.Add(NewRun(second, key));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());

        Assert.True(IsUniqueConstraintViolation(exception));
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteConnectionWithPreview_IsRestrictedAsync()
    {
        ImportPreview preview = await InsertPreviewAsync();

        await using PenguinPlankDbContext deleteContext = _fixture.CreateContext();
        IntegrationConnection tracked =
            await deleteContext.IntegrationConnections.SingleAsync(c => c.Id == preview.ConnectionId);
        deleteContext.IntegrationConnections.Remove(tracked);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => deleteContext.SaveChangesAsync());

        Assert.True(IsForeignKeyViolation(exception));

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.True(await verify.ImportPreviews.AnyAsync(p => p.Id == preview.Id));
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteContent_KeepsPreviewHeaderAsync()
    {
        ImportPreview preview = await InsertPreviewAsync();

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.ImportPreviewContents.Add(new ImportPreviewContent
            {
                PreviewId = preview.Id,
                RecordsBlob = [1, 2, 3],
                PlanBlob = [4, 5, 6],
                FormatVersion = 1,
            });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            ImportPreviewContent content =
                await context.ImportPreviewContents.SingleAsync(c => c.PreviewId == preview.Id);
            context.ImportPreviewContents.Remove(content);
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.ImportPreviewContents.AnyAsync(c => c.PreviewId == preview.Id));
        ImportPreview header = await verify.ImportPreviews.SingleAsync(p => p.Id == preview.Id);
        Assert.Equal(preview.FileSha256, header.FileSha256);
        Assert.Equal(ImportPreviewStatus.Active, header.Status);
    }

    [Fact]
    public async Task SaveChangesAsync_ContentWithoutPreview_ViolatesForeignKeyAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.ImportPreviewContents.Add(new ImportPreviewContent
        {
            PreviewId = Guid.NewGuid(),
            RecordsBlob = [1],
            PlanBlob = [2],
            FormatVersion = 1,
        });

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsForeignKeyViolation(exception));
    }

    private async Task<ImportPreview> InsertPreviewAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        IntegrationConnection connection = new()
        {
            Id = Guid.NewGuid(),
            Platform = "Shopify",
            Account = $"shop-{Guid.NewGuid():N}",
            Scopes = string.Empty,
            ApiVersion = "2025-01",
            EnabledCapabilities = string.Empty,
        };
        ImportPreview preview = new()
        {
            Id = Guid.NewGuid(),
            ConnectionId = connection.Id,
            Platform = connection.Platform,
            Account = connection.Account,
            CreatedByUserId = Guid.NewGuid(),
            FileName = "products_export.csv",
            FileSha256 = new string('a', 64),
            FileSizeBytes = 1024,
            RecordCount = 3,
            ColumnCount = 20,
            UnitOfMeasure = "each",
            DecisionsJson = "{}",
            OutcomeCountsJson = "{}",
            ExpiresAtUtc = new DateTimeOffset(2030, 1, 2, 0, 0, 0, TimeSpan.Zero),
        };
        context.IntegrationConnections.Add(connection);
        context.ImportPreviews.Add(preview);
        await context.SaveChangesAsync();
        return preview;
    }

    private static ImportRun NewRun(ImportPreview preview, string idempotencyKey) => new()
    {
        Id = Guid.NewGuid(),
        PreviewId = preview.Id,
        ConnectionId = preview.ConnectionId,
        AppliedByUserId = preview.CreatedByUserId,
        PreviewCreatedByUserId = preview.CreatedByUserId,
        FileName = preview.FileName,
        FileSha256 = preview.FileSha256,
        IdempotencyKey = idempotencyKey,
        AppliedAtUtc = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero),
    };

    // SQL Server error 2601 = duplicate key row; 2627 = unique constraint/PK violation.
    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sql
        && sql.Errors.Cast<SqlError>().Any(e => e.Number is 2601 or 2627);

    // SQL Server error 547 = foreign-key constraint conflict (INSERT, DELETE, or UPDATE).
    private static bool IsForeignKeyViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sql
        && sql.Errors.Cast<SqlError>().Any(e => e.Number == 547);
}
