using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Catalog.Import;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="EfImportPreviewStore"/> against a real isolated SQL Server database
/// (coding-standards §7; requirements 7.14, 7.16, 8.11, 13.9).
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class EfImportPreviewStoreTests
{
    private static readonly DateTimeOffset s_now = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly SqlServerDatabaseFixture _fixture;

    public EfImportPreviewStoreTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task SaveAsync_ThenReads_RoundTripsHeaderContentAndPlanAsync()
    {
        NewImportPreview preview = await NewPreviewAsync(s_now.AddHours(24));

        Guid id;
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            id = await CreateStore(context).SaveAsync(preview, CancellationToken.None);
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        EfImportPreviewStore store = CreateStore(verify);
        StoredImportPreview? header = await store.GetAsync(id, CancellationToken.None);
        ImportContent? content = await store.GetContentAsync(id, CancellationToken.None);
        ImportPlan? plan = await store.GetPlanAsync(id, CancellationToken.None);

        Assert.NotNull(header);
        Assert.Equal(ImportPreviewStatus.Active, header.Status);
        Assert.Equal(preview.FileSha256, header.FileSha256);
        Assert.Equal(TrackingMode.Serialized, header.Decisions.TypeTracking["boards"]);
        Assert.NotNull(content);
        Assert.Equal("0012345", content.Records[0].Values[0]);
        Assert.NotNull(plan);
        Assert.Empty(plan.Rows);
    }

    [Fact]
    public async Task SaveDecisionsAsync_StaleVersion_ReturnsStaleVersionAndKeepsStoredPlanAsync()
    {
        Guid id = await SaveAsync(NewPreviewAsync(s_now.AddHours(24)));
        string firstVersion = await ReadVersionAsync(id);
        ImportDecisions changed = Decisions(includeArchived: true);

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            Result first = await CreateStore(context)
                .SaveDecisionsAsync(id, firstVersion, changed, EmptyPlan(), CancellationToken.None);
            Assert.True(first.IsSuccess);
        }

        await using PenguinPlankDbContext stale = _fixture.CreateContext();
        Result second = await CreateStore(stale)
            .SaveDecisionsAsync(id, firstVersion, Decisions(includeArchived: false), EmptyPlan(), CancellationToken.None);

        Assert.True(second.IsFailure);
        Assert.Equal(ErrorCode.StaleVersion, second.Error.Code);

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        StoredImportPreview? header = await CreateStore(verify).GetAsync(id, CancellationToken.None);
        Assert.True(header!.Decisions.IncludeArchived);
    }

    [Fact]
    public async Task TryClaimForApplyAsync_ActiveThenClaimedOrExpired_ClaimsOnlyOnceAndNotWhenExpiredAsync()
    {
        Guid active = await SaveAsync(NewPreviewAsync(s_now.AddHours(1)));
        Guid expired = await SaveAsync(NewPreviewAsync(s_now.AddHours(1)));

        await using PenguinPlankDbContext context = _fixture.CreateContext();
        EfImportPreviewStore store = CreateStore(context);

        bool firstClaim = await store.TryClaimForApplyAsync(active, s_now, CancellationToken.None);
        bool secondClaim = await store.TryClaimForApplyAsync(active, s_now, CancellationToken.None);
        bool expiredClaim = await store.TryClaimForApplyAsync(expired, s_now.AddHours(1), CancellationToken.None);

        Assert.True(firstClaim);
        Assert.False(secondClaim);
        Assert.False(expiredClaim);
    }

    [Fact]
    public async Task MarkAppliedAsync_ClaimedPreview_DeletesBlobsAndKeepsHeaderAsync()
    {
        Guid id = await SaveAsync(NewPreviewAsync(s_now.AddHours(24)));

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            EfImportPreviewStore store = CreateStore(context);
            Assert.True(await store.TryClaimForApplyAsync(id, s_now, CancellationToken.None));
            await store.MarkAppliedAsync(id, Guid.NewGuid(), CancellationToken.None);
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        EfImportPreviewStore reader = CreateStore(verify);
        StoredImportPreview? header = await reader.GetAsync(id, CancellationToken.None);
        Assert.Equal(ImportPreviewStatus.Applied, header!.Status);
        Assert.Null(await reader.GetContentAsync(id, CancellationToken.None));
        Assert.Null(await reader.GetPlanAsync(id, CancellationToken.None));
    }

    [Fact]
    public async Task PurgeExpiredAsync_ExpiredActiveAndApplying_DeletesBlobsKeepsHeadersAndIsIdempotentAsync()
    {
        Guid dueActive = await SaveAsync(NewPreviewAsync(s_now.AddMinutes(-5)));
        Guid dueApplying = await SaveAsync(NewPreviewAsync(s_now.AddMinutes(-5)));
        Guid notDue = await SaveAsync(NewPreviewAsync(s_now.AddHours(5)));

        await using (PenguinPlankDbContext claim = _fixture.CreateContext())
        {
            // Claim while still unexpired to simulate a crash after the claim.
            Assert.True(await CreateStore(claim).TryClaimForApplyAsync(dueApplying, s_now.AddMinutes(-10), CancellationToken.None));
        }

        await using PenguinPlankDbContext context = _fixture.CreateContext();
        EfImportPreviewStore store = CreateStore(context);

        int purged = await store.PurgeExpiredAsync(s_now, 1000, CancellationToken.None);
        int again = await store.PurgeExpiredAsync(s_now, 1000, CancellationToken.None);

        Assert.True(purged >= 2);
        Assert.Equal(0, again);

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        EfImportPreviewStore reader = CreateStore(verify);
        Assert.Equal(ImportPreviewStatus.Expired, (await reader.GetAsync(dueActive, CancellationToken.None))!.Status);
        Assert.Equal(ImportPreviewStatus.Expired, (await reader.GetAsync(dueApplying, CancellationToken.None))!.Status);
        Assert.Null(await reader.GetPlanAsync(dueActive, CancellationToken.None));
        Assert.Equal(ImportPreviewStatus.Active, (await reader.GetAsync(notDue, CancellationToken.None))!.Status);
        Assert.NotNull(await reader.GetPlanAsync(notDue, CancellationToken.None));
    }

    private static EfImportPreviewStore CreateStore(PenguinPlankDbContext context) =>
        new(context, new EfConcurrentUpdateExecutor(context), new FakeTimeProvider(s_now));

    private static ImportDecisions Decisions(bool includeArchived) => new(
        includeArchived,
        new Dictionary<string, TrackingMode> { ["boards"] = TrackingMode.Serialized },
        new HashSet<int> { 2 },
        new HashSet<int>(),
        new Dictionary<int, bool> { [3] = false });

    private static ImportPlan EmptyPlan() => new(
        [],
        [],
        new Dictionary<ImportRowOutcome, int> { [ImportRowOutcome.Create] = 0 },
        new Dictionary<ImportSeverity, int>(),
        0,
        0,
        0,
        []);

    private async Task<Guid> SaveAsync(Task<NewImportPreview> preview)
    {
        NewImportPreview value = await preview;
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await CreateStore(context).SaveAsync(value, CancellationToken.None);
    }

    private async Task<string> ReadVersionAsync(Guid id)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return (await CreateStore(context).GetAsync(id, CancellationToken.None))!.ETagToken;
    }

    private async Task<NewImportPreview> NewPreviewAsync(DateTimeOffset expiresAtUtc)
    {
        var connection = new IntegrationConnection
        {
            Id = Guid.NewGuid(),
            Platform = "Shopify",
            Account = $"shop-{Guid.NewGuid():N}",
            Scopes = string.Empty,
            ApiVersion = "2025-01",
            EnabledCapabilities = string.Empty,
        };

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.IntegrationConnections.Add(connection);
            await context.SaveChangesAsync();
        }

        var content = new ImportContent(
            ["Handle", "Variant Barcode", "Cost per item"],
            [true, true, false],
            [new CsvRecord(1, 2, ["0012345", "caf\u00e9"])],
            [],
            []);

        return new NewImportPreview(
            Guid.NewGuid(),
            connection.Id,
            connection.Platform,
            connection.Account,
            Guid.NewGuid(),
            "products_export.csv",
            new string('b', 64),
            2048,
            1,
            3,
            "each",
            Decisions(includeArchived: false),
            s_now,
            expiresAtUtc,
            content,
            EmptyPlan());
    }
}
