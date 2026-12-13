using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Media;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for the schema added by migration <c>AddSocialDrafts</c>, exercised against a
/// real isolated SQL Server database built from the actual migrations (coding-standards §7).
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class SocialDraftSchemaTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public SocialDraftSchemaTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("SocialDrafts")]
    [InlineData("SocialDraftPhotos")]
    public async Task Migrate_CreatesSocialTablesAsync(string tableName)
    {
        long count = await ScalarAsync(
            "SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = @name",
            new SqlParameter("@name", tableName));

        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData("IX_SocialDrafts_TargetDate_UpdatedAtUtc", "TargetDate,UpdatedAtUtc")]
    [InlineData("IX_SocialDrafts_SourceType_SourceId", "SourceType,SourceId")]
    [InlineData("IX_SocialDraftPhotos_SocialDraftId_SortOrder", "SocialDraftId,SortOrder")]
    public async Task Migrate_CreatesNonUniqueIndexAsync(string indexName, string expectedColumns)
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new(
            "SELECT i.is_unique, c.name FROM sys.indexes i " +
            "JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id " +
            "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "WHERE i.name = @name ORDER BY ic.key_ordinal",
            connection);
        command.Parameters.AddWithValue("@name", indexName);

        List<string> columns = [];
        bool isUnique = true;
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            isUnique = reader.GetBoolean(0);
            columns.Add(reader.GetString(1));
        }

        Assert.False(isUnique);
        Assert.Equal(expectedColumns, string.Join(',', columns));
    }

    [Fact]
    public async Task SaveChangesAsync_DraftWithLibraryAndUploadPhotos_RoundTripsAsync()
    {
        MediaAsset asset = await InsertMediaAssetAsync();
        SocialDraft draft = NewDraft();
        draft.TargetDate = new DateOnly(2026, 12, 12);
        draft.FacebookCaption = new string('f', 5000);
        draft.InstagramCaption = "Caption \u00B7 with unicode";
        draft.FacebookStatus = SocialChannelStatus.Scheduled;
        draft.InstagramStatus = SocialChannelStatus.Published;
        draft.InstagramPostUrl = "https://www.instagram.com/p/abc/";

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.SocialDrafts.Add(draft);
            context.SocialDraftPhotos.Add(NewPhoto(draft.Id, 0, mediaAssetId: asset.Id));
            context.SocialDraftPhotos.Add(NewPhoto(draft.Id, 1, storageKey: "random-key-1"));
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        SocialDraft loaded = await verify.SocialDrafts.SingleAsync(d => d.Id == draft.Id);
        List<SocialDraftPhoto> photos = await verify.SocialDraftPhotos
            .Where(p => p.SocialDraftId == draft.Id)
            .OrderBy(p => p.SortOrder)
            .ToListAsync();

        Assert.Equal(SocialSourceType.Batch, loaded.SourceType);
        Assert.Equal(SocialTemplate.BehindTheScenes, loaded.Template);
        Assert.Equal(SocialChannelStatus.Scheduled, loaded.FacebookStatus);
        Assert.Equal(SocialChannelStatus.Published, loaded.InstagramStatus);
        Assert.Equal(new DateOnly(2026, 12, 12), loaded.TargetDate);
        Assert.Equal(5000, loaded.FacebookCaption.Length);
        Assert.Equal(draft.InstagramCaption, loaded.InstagramCaption);
        Assert.Equal(2, photos.Count);
        Assert.Equal(asset.Id, photos[0].MediaAssetId);
        Assert.Null(photos[0].StorageKey);
        Assert.Null(photos[1].MediaAssetId);
        Assert.Equal("random-key-1", photos[1].StorageKey);

        Assert.Equal("Batch", await StringColumnAsync("SocialDrafts", "SourceType", draft.Id));
        Assert.Equal("BehindTheScenes", await StringColumnAsync("SocialDrafts", "Template", draft.Id));
        Assert.Equal("Scheduled", await StringColumnAsync("SocialDrafts", "FacebookStatus", draft.Id));
        Assert.Equal("Published", await StringColumnAsync("SocialDrafts", "InstagramStatus", draft.Id));
    }

    [Theory]
    [InlineData("FacebookStatus", "Live")]
    [InlineData("InstagramStatus", "Live")]
    [InlineData("SourceType", "Order")]
    [InlineData("Template", "Clearance")]
    public async Task Update_InvalidEnumText_ViolatesCheckConstraintAsync(string column, string badValue)
    {
        SocialDraft draft = await InsertDraftAsync();

        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(
            $"UPDATE SocialDrafts SET [{column}] = @value WHERE Id = @id",
            new SqlParameter("@value", badValue),
            new SqlParameter("@id", draft.Id)));

        Assert.Contains(exception.Errors.Cast<SqlError>(), e => e.Number == 547);
    }

    [Fact]
    public async Task SaveChangesAsync_PhotoWithBothSources_ViolatesCheckConstraintAsync()
    {
        SocialDraft draft = await InsertDraftAsync();
        MediaAsset asset = await InsertMediaAssetAsync();

        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.SocialDraftPhotos.Add(NewPhoto(draft.Id, 0, mediaAssetId: asset.Id, storageKey: "both"));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsCheckOrForeignKeyViolation(exception));
    }

    [Fact]
    public async Task SaveChangesAsync_PhotoWithNeitherSource_ViolatesCheckConstraintAsync()
    {
        SocialDraft draft = await InsertDraftAsync();

        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.SocialDraftPhotos.Add(NewPhoto(draft.Id, 0));

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(IsCheckOrForeignKeyViolation(exception));
    }

    [Fact]
    public async Task SaveChangesAsync_PhotosWithSameSortOrder_AreAllowedAsync()
    {
        SocialDraft draft = await InsertDraftAsync();

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.SocialDraftPhotos.Add(NewPhoto(draft.Id, 0, storageKey: "dup-a"));
            context.SocialDraftPhotos.Add(NewPhoto(draft.Id, 0, storageKey: "dup-b"));
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(2, await verify.SocialDraftPhotos.CountAsync(p => p.SocialDraftId == draft.Id));
    }

    [Fact]
    public async Task SaveChangesAsync_UpdateDraft_ChangesRowVersionAsync()
    {
        SocialDraft draft = await InsertDraftAsync();

        await using PenguinPlankDbContext context = _fixture.CreateContext();
        SocialDraft tracked = await context.SocialDrafts.SingleAsync(d => d.Id == draft.Id);
        byte[] before = tracked.RowVersion.ToArray();
        tracked.FacebookCaption = "Edited";
        await context.SaveChangesAsync();

        Assert.NotEqual(before, tracked.RowVersion);
    }

    [Fact]
    public async Task SaveChangesAsync_StaleDraftEdit_ThrowsConcurrencyExceptionAsync()
    {
        SocialDraft draft = await InsertDraftAsync();

        await using PenguinPlankDbContext first = _fixture.CreateContext();
        await using PenguinPlankDbContext second = _fixture.CreateContext();
        SocialDraft firstCopy = await first.SocialDrafts.SingleAsync(d => d.Id == draft.Id);
        SocialDraft secondCopy = await second.SocialDrafts.SingleAsync(d => d.Id == draft.Id);
        firstCopy.FacebookCaption = "First";
        secondCopy.FacebookCaption = "Second";
        await first.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteMediaAssetUsedByDraftPhoto_IsRestrictedAsync()
    {
        SocialDraft draft = await InsertDraftAsync();
        MediaAsset asset = await InsertMediaAssetAsync();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.SocialDraftPhotos.Add(NewPhoto(draft.Id, 0, mediaAssetId: asset.Id));
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext deleteContext = _fixture.CreateContext();
        MediaAsset tracked = await deleteContext.MediaAssets.SingleAsync(m => m.Id == asset.Id);
        deleteContext.MediaAssets.Remove(tracked);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => deleteContext.SaveChangesAsync());

        Assert.True(IsForeignKeyViolation(exception));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.True(await verify.MediaAssets.AnyAsync(m => m.Id == asset.Id));
    }

    [Fact]
    public async Task SaveChangesAsync_DeleteDraftWithPhotos_IsRestrictedAsync()
    {
        SocialDraft draft = await InsertDraftAsync();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.SocialDraftPhotos.Add(NewPhoto(draft.Id, 0, storageKey: "keep"));
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext deleteContext = _fixture.CreateContext();
        SocialDraft tracked = await deleteContext.SocialDrafts.SingleAsync(d => d.Id == draft.Id);
        deleteContext.SocialDrafts.Remove(tracked);

        DbUpdateException exception =
            await Assert.ThrowsAsync<DbUpdateException>(() => deleteContext.SaveChangesAsync());

        Assert.True(IsForeignKeyViolation(exception));
    }

    private static SocialDraft NewDraft() => new()
    {
        Id = Guid.NewGuid(),
        SourceType = SocialSourceType.Batch,
        SourceId = Guid.NewGuid(),
        VariantId = Guid.NewGuid(),
        Template = SocialTemplate.BehindTheScenes,
        SourceLabel = "Cherry cutting board",
        FacebookCaption = "Facebook caption",
        InstagramCaption = "Instagram caption",
        FactsSnapshot = "{}",
    };

    private static SocialDraftPhoto NewPhoto(
        Guid draftId,
        int sortOrder,
        Guid? mediaAssetId = null,
        string? storageKey = null) => new()
        {
            Id = Guid.NewGuid(),
            SocialDraftId = draftId,
            SortOrder = sortOrder,
            MediaAssetId = mediaAssetId,
            StorageKey = storageKey,
            MimeType = "image/jpeg",
            SizeBytes = 1024,
            Checksum = new string('a', 64),
        };

    private async Task<SocialDraft> InsertDraftAsync()
    {
        SocialDraft draft = NewDraft();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.SocialDrafts.Add(draft);
        await context.SaveChangesAsync();
        return draft;
    }

    private async Task<MediaAsset> InsertMediaAssetAsync()
    {
        MediaAsset asset = new()
        {
            Id = Guid.NewGuid(),
            StorageKey = $"media-{Guid.NewGuid():N}",
            MimeType = "image/jpeg",
            SizeBytes = 2048,
            Checksum = new string('b', 64),
        };
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.MediaAssets.Add(asset);
        await context.SaveChangesAsync();
        return asset;
    }

    private async Task<long> ScalarAsync(string sql, params SqlParameter[] parameters)
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new(sql, connection);
        command.Parameters.AddRange(parameters);
        object? result = await command.ExecuteScalarAsync();
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task ExecuteAsync(string sql, params SqlParameter[] parameters)
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<string?> StringColumnAsync(string table, string column, Guid id)
    {
        await using SqlConnection connection = new(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new($"SELECT [{column}] FROM [{table}] WHERE Id = @id", connection);
        command.Parameters.AddWithValue("@id", id);
        return (string?)await command.ExecuteScalarAsync();
    }

    // SQL Server error 547 = check or foreign-key constraint conflict.
    private static bool IsCheckOrForeignKeyViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sql
        && sql.Errors.Cast<SqlError>().Any(e => e.Number == 547);

    private static bool IsForeignKeyViolation(DbUpdateException exception) =>
        IsCheckOrForeignKeyViolation(exception);
}
