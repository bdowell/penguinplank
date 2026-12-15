using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Media;
using PenguinPlank.Domain.Publishing;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;
using Xunit.Abstractions;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Migration tests of <c>AddSocialPublishing</c> against data: a full-history migration of an empty database, a populated
/// database at the previous migration compared table by table before and after, and a measurement of duration and locks on a
/// larger <c>SocialDrafts</c> volume. Every test creates and drops its own database. The measurement is diagnostic: it is
/// written to the test output and never asserts on time.
/// </summary>
public sealed class PublishingMigrationDataTests
{
    private const string PreviousMigration = "20261212155008_AddSocialDrafts";
    private const string PublishingMigration = "20261215170323_AddSocialPublishing";
    private const int LargeDraftCount = 10_000;
    private readonly ITestOutputHelper _output;
    public PublishingMigrationDataTests(ITestOutputHelper output)
    {
        _output = output;
    }
    [Fact]
    public async Task Migrate_EmptyDatabaseThroughTheFullHistory_SucceedsAndTheSchemaMatchesTheModelAsync()
    {
        await using IsolatedDatabase database = await IsolatedDatabase.CreateAsync();
        await using PenguinPlankDbContext context = database.Db.CreateContext();
        await context.Database.MigrateAsync();
        string[] declared = [.. context.GetService<IMigrationsAssembly>().Migrations.Keys.Order(StringComparer.Ordinal)];
        string[] applied = [.. (await context.Database.GetAppliedMigrationsAsync()).Order(StringComparer.Ordinal)];
        Assert.Equal(declared, applied);
        Assert.Contains(PublishingMigration, applied);
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Equal(8, await database.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM sys.tables WHERE name IN ({PublishingMigrationTests.NewTableList})"));
        Assert.Equal(13, await database.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM sys.triggers WHERE parent_id IN (SELECT object_id FROM sys.tables WHERE name IN ({PublishingMigrationTests.NewTableList}))"));
    }
    [Fact]
    public async Task Up_PopulatedDatabase_LeavesEveryExistingTableIdenticalAndAddsOnlyOneHistoryRowAsync()
    {
        await using IsolatedDatabase database = await IsolatedDatabase.CreateAsync();
        await using PenguinPlankDbContext context = database.Db.CreateContext();
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        await SeedRepresentativeDataAsync(database.Db);
        List<string> historyBefore = await database.Db.StringsAsync("SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId");
        Dictionary<string, TableFingerprint> before = await FingerprintsAsync(database.Db);
        foreach (string populated in new[] { "Products", "ProductVariants", "InventoryBalances", "Events", "Sales", "SaleLines", "SocialDrafts", "SocialDraftPhotos", "PublishingDrafts", "PublishingApprovals", "PublishingResults" })
        {
            Assert.True(before[populated].Rows > 0, $"{populated} must hold rows so the comparison is meaningful.");
        }
        Assert.Equal(3, before["SocialDrafts"].Rows);
        Assert.DoesNotContain("__EFMigrationsHistory", before.Keys);
        Assert.DoesNotContain("PublishApprovals", before.Keys);
        await migrator.MigrateAsync(PublishingMigration);
        Dictionary<string, TableFingerprint> after = await FingerprintsAsync(database.Db, excludeTables: PublishingSchemaTests.NewTables);
        Assert.Equal(before.Keys.Order(StringComparer.Ordinal), after.Keys.Order(StringComparer.Ordinal));
        foreach (KeyValuePair<string, TableFingerprint> table in before)
        {
            Assert.True(table.Value == after[table.Key], $"{table.Key} changed: before {table.Value}, after {after[table.Key]}");
        }
        List<string> historyAfter = await database.Db.StringsAsync("SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId");
        Assert.Equal([.. historyBefore, PublishingMigration], historyAfter);
        Assert.Equal(0, await TotalNewRowsAsync(database.Db));
        _output.WriteLine($"Compared {before.Count} existing tables (row count, CHECKSUM_AGG(BINARY_CHECKSUM(*)) and SHA2-256 over the rows ordered by primary key): identical; history rows {historyBefore.Count} -> {historyAfter.Count}.");
    }
    [Fact]
    public async Task Up_TenThousandDrafts_MeasuresDurationAndTheLocksTakenOnSocialDraftsAsync()
    {
        await using IsolatedDatabase database = await IsolatedDatabase.CreateAsync();
        await using PenguinPlankDbContext context = database.Db.CreateContext();
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        Guid template = await database.Db.InsertDraftAsync();
        await database.Db.ExecuteAsync(CloneDraftsSql, new SqlParameter("@count", LargeDraftCount - 1), new SqlParameter("@template", template));
        TableFingerprint draftsBefore = (await FingerprintsAsync(database.Db, includeOnly: "SocialDrafts"))["SocialDrafts"];
        Assert.Equal(LargeDraftCount, draftsBefore.Rows);
        // Deterministic capture: run every statement of the migration script in one explicit transaction, read the locks the
        // session holds before the commit, then roll back. The locks of a transaction are held until it ends, so this shows
        // what the statements (including the foreign key to SocialDrafts) acquired.
        string migrationScript = migrator.GenerateScript(PreviousMigration, PublishingMigration).TrimEnd();
        const string goLine = "GO";
        Assert.EndsWith(goLine, migrationScript, StringComparison.Ordinal);
        string withoutCommit = migrationScript[..^goLine.Length].TrimEnd();
        Assert.EndsWith("COMMIT;", withoutCommit, StringComparison.Ordinal);
        IReadOnlyList<string> batches = SqlScriptRunner.SplitBatches(withoutCommit[..^"COMMIT;".Length]);
        List<string> transactionLocks;
        TimeSpan statementsDuration;
        await using (SqlConnection connection = await database.Db.OpenAsync())
        {
            Stopwatch statements = Stopwatch.StartNew();
            await SqlScriptRunner.ExecuteAsync(connection, batches);
            statementsDuration = statements.Elapsed;
            transactionLocks = await LockSummaryAsync(connection, "request_session_id = @@SPID");
            await PublishingDb.ExecuteAsync(connection, null, "ROLLBACK;");
        }
        Assert.NotEmpty(transactionLocks);
        Assert.Equal(0, await database.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM sys.tables WHERE name IN ({PublishingMigrationTests.NewTableList})"));
        // The real Up through EF Core, timed, with a second connection sampling locks while it runs. Sampling is diagnostic only.
        Dictionary<string, int> sampled = [];
        int samples = 0;
        await using SqlConnection sampler = await database.Db.OpenAsync();
        Stopwatch up = Stopwatch.StartNew();
        Task migration = migrator.MigrateAsync(PublishingMigration);
        TimeSpan upDuration;
        do
        {
            foreach (string lockRow in await LockSummaryAsync(sampler, "request_session_id <> @@SPID"))
            {
                sampled[lockRow] = sampled.GetValueOrDefault(lockRow) + 1;
            }
            samples++;
            await Task.Yield();
        }
        while (!migration.IsCompleted);
        await migration;
        upDuration = up.Elapsed;
        Assert.Equal(8, await database.Db.ScalarAsync<int>($"SELECT COUNT(*) FROM sys.tables WHERE name IN ({PublishingMigrationTests.NewTableList})"));
        TableFingerprint draftsAfter = (await FingerprintsAsync(database.Db, includeOnly: "SocialDrafts"))["SocialDrafts"];
        Assert.Equal(draftsBefore, draftsAfter);
        _output.WriteLine($"Measured on a test database (hardware unspecified), SocialDrafts rows: {draftsAfter.Rows}.");
        _output.WriteLine($"Up through EF Core MigrateAsync: {upDuration.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture)} ms (includes the samples below).");
        _output.WriteLine($"Migration script statements in one explicit transaction, before commit: {statementsDuration.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture)} ms.");
        _output.WriteLine("Locks held on SocialDrafts and the new tables by the explicit transaction before commit (table|resource type|mode|status|count):");
        transactionLocks.ForEach(_output.WriteLine);
        _output.WriteLine($"Locks seen by a second connection during the real Up ({samples} samples; each line shows in how many samples it was seen):");
        foreach (KeyValuePair<string, int> pair in sampled.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            _output.WriteLine($"{pair.Key} seen in {pair.Value}");
        }
        if (sampled.Count == 0)
        {
            _output.WriteLine($"(the sampler caught no lock: the migration finished within {samples} sampling round trip(s))");
        }
    }
    /// <summary>Locks on the <c>SocialDrafts</c> table or on any new table held by the sessions selected by <paramref name="sessionFilter"/>.</summary>
    private static async Task<List<string>> LockSummaryAsync(SqlConnection connection, string sessionFilter)
    {
        string sql =
            "SELECT CAST(OBJECT_NAME(l.resource_associated_entity_id) AS nvarchar(128)) " +
            "+ N'|' + l.resource_type + N'|' + l.request_mode + N'|' + l.request_status + N'|' + CAST(COUNT_BIG(*) AS nvarchar(20)) " +
            "FROM sys.dm_tran_locks l WHERE l.resource_database_id = DB_ID() AND l.resource_type = N'OBJECT' AND " + sessionFilter + " " +
            "AND (l.resource_associated_entity_id = OBJECT_ID(N'dbo.SocialDrafts') OR l.resource_associated_entity_id IN (SELECT object_id FROM sys.tables WHERE name IN (" + PublishingMigrationTests.NewTableList + "))) " +
            "GROUP BY l.resource_associated_entity_id, l.resource_type, l.request_mode, l.request_status ORDER BY 1";
        await using SqlCommand command = new(sql, connection);
        List<string> rows = [];
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }
        return rows;
    }
    private const string CloneDraftsSql =
        "DECLARE @columns nvarchar(max) = (SELECT STRING_AGG(QUOTENAME(c.name), N', ') FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID(N'dbo.SocialDrafts') AND c.name <> N'Id' AND t.name <> N'timestamp'); " +
        "DECLARE @sourceColumns nvarchar(max) = (SELECT STRING_AGG(N'source.' + QUOTENAME(c.name), N', ') FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID(N'dbo.SocialDrafts') AND c.name <> N'Id' AND t.name <> N'timestamp'); " +
        "DECLARE @sql nvarchar(max) = N'INSERT INTO dbo.SocialDrafts (Id, ' + @columns + N') SELECT NEWID(), ' + @sourceColumns + N' FROM (SELECT TOP (@count) 1 AS One FROM sys.all_objects a CROSS JOIN sys.all_objects b) numbers CROSS JOIN (SELECT * FROM dbo.SocialDrafts WHERE Id = @template) source'; " +
        "EXEC sp_executesql @sql, N'@count int, @template uniqueidentifier', @count = @count, @template = @template;";
    private static async Task<int> TotalNewRowsAsync(PublishingDb db)
    {
        int total = 0;
        foreach (string table in PublishingSchemaTests.NewTables)
        {
            total += await db.ScalarAsync<int>($"SELECT COUNT(*) FROM [dbo].[{table}]");
        }
        return total;
    }
    /// <summary>
    /// Row count, <c>CHECKSUM_AGG(BINARY_CHECKSUM(*))</c> and a SHA2-256 hash of the rows (ordered by primary key, as XML) of every
    /// user table except <c>__EFMigrationsHistory</c>, the tables in <paramref name="excludeTables"/>, or limited to one table.
    /// </summary>
    private static async Task<Dictionary<string, TableFingerprint>> FingerprintsAsync(PublishingDb db, IReadOnlyCollection<string>? excludeTables = null, string? includeOnly = null)
    {
        List<string> tables = await db.StringsAsync("SELECT name FROM sys.tables WHERE is_ms_shipped = 0 AND name <> N'__EFMigrationsHistory' ORDER BY name");
        Dictionary<string, TableFingerprint> result = [];
        foreach (string table in tables.Where(name => (excludeTables is null || !excludeTables.Contains(name)) && (includeOnly is null || name == includeOnly)))
        {
            List<string> keyColumns = await db.StringsAsync(
                "SELECT c.name FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id WHERE i.is_primary_key = 1 AND i.object_id = OBJECT_ID(@table) ORDER BY ic.key_ordinal",
                new SqlParameter("@table", $"dbo.{table}"));
            Assert.NotEmpty(keyColumns);
            string order = string.Join(", ", keyColumns.Select(column => $"[{column}]"));
            long rows = await db.ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM [dbo].[{table}]");
            int checksum = await db.ScalarAsync<int>($"SELECT ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM(*)), 0) FROM [dbo].[{table}]");
            string hash = await db.ScalarAsync<string>($"SELECT CONVERT(varchar(64), HASHBYTES('SHA2_256', CAST(ISNULL((SELECT * FROM [dbo].[{table}] ORDER BY {order} FOR XML RAW, BINARY BASE64), N'') AS nvarchar(max))), 2)");
            result[table] = new TableFingerprint(rows, checksum, hash);
        }
        return result;
    }
    /// <summary>Products, variants, a location with stock, an event with a sale, drafts in three statuses with photos, and legacy publishing rows.</summary>
    private static async Task SeedRepresentativeDataAsync(PublishingDb db)
    {
        await using PenguinPlankDbContext context = db.CreateContext();
        Product product = SocialSeed.NewProduct();
        ProductVariant variant = SocialSeed.NewVariant(product.Id);
        ProductVariant secondVariant = SocialSeed.NewVariant(product.Id);
        Location location = new() { Id = Guid.NewGuid(), LocationCode = $"LOC-{Guid.NewGuid():N}", Name = "Workshop", Type = LocationType.Workshop, CreatedAtUtc = SocialSeed.Now, UpdatedAtUtc = SocialSeed.Now };
        InventoryBalance balance = new() { Id = Guid.NewGuid(), VariantId = variant.Id, LocationId = location.Id, Quantity = 12, UnitCost = 14.25m, CreatedAtUtc = SocialSeed.Now, UpdatedAtUtc = SocialSeed.Now };
        Event marketEvent = SocialSeed.NewEvent();
        Sale sale = new() { Id = Guid.NewGuid(), Channel = "Event", EventId = marketEvent.Id, SaleDate = SocialSeed.Now, Subtotal = 90m, GrandTotal = 90m, CreatedAtUtc = SocialSeed.Now, UpdatedAtUtc = SocialSeed.Now };
        SaleLine saleLine = new() { Id = Guid.NewGuid(), SaleId = sale.Id, VariantId = variant.Id, Quantity = 2, UnitPrice = 45m, CreatedAtUtc = SocialSeed.Now, UpdatedAtUtc = SocialSeed.Now };
        MediaAsset asset = SocialSeed.NewAsset("image/jpeg", "Board");
        SocialDraft draft = NewDraft(marketEvent.Id, SocialChannelStatus.Draft, SocialChannelStatus.Draft);
        SocialDraft scheduled = NewDraft(marketEvent.Id, SocialChannelStatus.Scheduled, SocialChannelStatus.Draft);
        scheduled.TargetDate = new DateOnly(2026, 12, 20);
        SocialDraft published = NewDraft(marketEvent.Id, SocialChannelStatus.Published, SocialChannelStatus.Published);
        published.FacebookPostUrl = "https://example.invalid/post/1";
        published.InstagramPostUrl = "https://example.invalid/post/2";
        published.FacebookStatusChangedAtUtc = SocialSeed.Now;
        published.InstagramStatusChangedAtUtc = SocialSeed.Now;
        PublishingDraft legacyDraft = new() { Id = Guid.NewGuid(), ReferenceType = "SocialDraft", ReferenceId = published.Id, Destination = "Facebook", ContentSnapshot = "{}", ScheduledAtUtc = SocialSeed.Now, CreatedAtUtc = SocialSeed.Now, UpdatedAtUtc = SocialSeed.Now };
        PublishingApproval legacyApproval = new() { Id = Guid.NewGuid(), PublishingDraftId = legacyDraft.Id, ApprovedAtUtc = SocialSeed.Now, Note = "legacy", CreatedAtUtc = SocialSeed.Now, UpdatedAtUtc = SocialSeed.Now };
        PublishingResult legacyResult = new() { Id = Guid.NewGuid(), PublishingDraftId = legacyDraft.Id, RemoteId = "remote-1", Status = "Published", CompletedAtUtc = SocialSeed.Now, CreatedAtUtc = SocialSeed.Now, UpdatedAtUtc = SocialSeed.Now };
        context.Products.Add(product);
        context.ProductVariants.AddRange(variant, secondVariant);
        context.Locations.Add(location);
        context.InventoryBalances.Add(balance);
        context.Events.Add(marketEvent);
        context.MediaAssets.Add(asset);
        context.Sales.Add(sale);
        await context.SaveChangesAsync();
        context.SaleLines.Add(saleLine);
        context.SocialDrafts.AddRange(draft, scheduled, published);
        await context.SaveChangesAsync();
        context.SocialDraftPhotos.AddRange(
            NewPhoto(published.Id, 0, mediaAssetId: asset.Id, storageKey: null),
            NewPhoto(published.Id, 1, mediaAssetId: null, storageKey: $"upload-{Guid.NewGuid():N}"),
            NewPhoto(scheduled.Id, 0, mediaAssetId: null, storageKey: $"upload-{Guid.NewGuid():N}"));
        context.PublishingDrafts.Add(legacyDraft);
        await context.SaveChangesAsync();
        context.PublishingApprovals.Add(legacyApproval);
        context.PublishingResults.Add(legacyResult);
        await context.SaveChangesAsync();
    }
    private static SocialDraft NewDraft(Guid eventId, SocialChannelStatus facebook, SocialChannelStatus instagram) => new()
    {
        Id = Guid.NewGuid(),
        SourceType = SocialSourceType.Event,
        SourceId = eventId,
        Template = SocialTemplate.MarketAnnouncement,
        SourceLabel = "Holiday Market",
        FacebookCaption = "Facebook caption",
        InstagramCaption = "Instagram caption",
        FacebookStatus = facebook,
        InstagramStatus = instagram,
        FactsSnapshot = "{}",
        CreatedAtUtc = SocialSeed.Now,
        UpdatedAtUtc = SocialSeed.Now,
    };
    private static SocialDraftPhoto NewPhoto(Guid draftId, int order, Guid? mediaAssetId, string? storageKey) => new()
    {
        Id = Guid.NewGuid(),
        SocialDraftId = draftId,
        SortOrder = order,
        MediaAssetId = mediaAssetId,
        StorageKey = storageKey,
        MimeType = "image/jpeg",
        SizeBytes = 2048,
        Checksum = new string('c', 64),
        CreatedAtUtc = SocialSeed.Now,
        UpdatedAtUtc = SocialSeed.Now,
    };
    private sealed record TableFingerprint(long Rows, int Checksum, string Hash);
}
