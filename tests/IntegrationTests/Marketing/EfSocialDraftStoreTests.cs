using IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Infrastructure.Marketing;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;

namespace IntegrationTests.Marketing;

/// <summary>
/// The draft store against real SQL Server. Uses its own database per test class so list assertions see only the
/// drafts this class creates.
/// </summary>
public sealed class EfSocialDraftStoreTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly DateTimeOffset s_t0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly int[] s_firstTwo = [0, 1];
    private static readonly int[] s_firstThree = [0, 1, 2];

    private readonly SqlServerDatabaseFixture _fixture;

    public EfSocialDraftStoreTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task GetAsync_InsertedDraftWithPhotos_RoundTripsPhotosInOrderAsync()
    {
        SocialDraft draft = NewDraft();
        await InsertAsync(draft);
        SocialDraftPhoto third = NewPhoto(draft.Id);
        SocialDraftPhoto first = NewPhoto(draft.Id);
        SocialDraftPhoto second = NewPhoto(draft.Id);
        foreach (SocialDraftPhoto photo in new[] { third, first, second })
        {
            Assert.True((await WithStoreAsync(store => store.AddPhotoAsync(photo, 10, CancellationToken.None))).IsSuccess);
        }

        Result<SocialDraftWithPhotos> result = await WithStoreAsync(store => store.GetAsync(draft.Id, CancellationToken.None));

        Assert.True(result.IsSuccess);
        Assert.Equal(draft.FacebookCaption, result.Value.Draft.FacebookCaption);
        Assert.Equal(draft.FactsSnapshot, result.Value.Draft.FactsSnapshot);
        Assert.Equal(new[] { third.Id, first.Id, second.Id }, result.Value.Photos.Select(photo => photo.Id));
        Assert.Equal(s_firstThree, result.Value.Photos.Select(photo => photo.SortOrder));
        Assert.NotEmpty(result.Value.Draft.RowVersion);
    }

    [Fact]
    public async Task GetAsync_UnknownDraft_ReturnsNotFoundAsync()
    {
        Result<SocialDraftWithPhotos> result = await WithStoreAsync(store => store.GetAsync(Guid.NewGuid(), CancellationToken.None));

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task ListAsync_SortsByTargetDateThenNewestUpdateWithNoDateLastAsync()
    {
        await using IsolatedDatabase isolated = await IsolatedDatabase.CreateAsync();
        SocialDraft later = NewDraft(date: new DateOnly(2026, 12, 20), updated: s_t0);
        SocialDraft earlierOlder = NewDraft(date: new DateOnly(2026, 12, 10), updated: s_t0);
        SocialDraft earlierNewer = NewDraft(date: new DateOnly(2026, 12, 10), updated: s_t0.AddHours(1));
        SocialDraft undated = NewDraft(date: null, updated: s_t0.AddDays(1));
        foreach (SocialDraft draft in new[] { later, earlierOlder, undated, earlierNewer })
        {
            await InsertAsync(draft, isolated.Fixture);
        }

        Page<SocialDraftSummary> all = await ListAsync(SocialDraftFilter.All, new PageRequest(1, 50), isolated.Fixture);
        Page<SocialDraftSummary> secondPage = await ListAsync(SocialDraftFilter.All, new PageRequest(2, 3), isolated.Fixture);

        Assert.Equal(new[] { earlierNewer.Id, earlierOlder.Id, later.Id, undated.Id }, all.Items.Select(item => item.Id));
        Assert.Equal(4, all.TotalCount);
        Assert.Equal(new[] { undated.Id }, secondPage.Items.Select(item => item.Id));
        Assert.Equal(2, secondPage.PageNumber);
        Assert.Equal("Cherry cutting board", all.Items[0].SourceLabel);
    }

    [Fact]
    public async Task ListAsync_FiltersByChannelStatusAsync()
    {
        await using IsolatedDatabase isolated = await IsolatedDatabase.CreateAsync();
        SocialDraft bothDraft = NewDraft();
        SocialDraft oneScheduled = NewDraft();
        oneScheduled.FacebookStatus = SocialChannelStatus.Scheduled;
        SocialDraft instagramOnlyDraft = NewDraft();
        instagramOnlyDraft.FacebookStatus = SocialChannelStatus.Published;
        SocialDraft done = NewDraft();
        done.FacebookStatus = SocialChannelStatus.Published;
        done.InstagramStatus = SocialChannelStatus.Published;
        SocialDraft scheduledBoth = NewDraft();
        scheduledBoth.FacebookStatus = SocialChannelStatus.Scheduled;
        scheduledBoth.InstagramStatus = SocialChannelStatus.Published;
        foreach (SocialDraft draft in new[] { bothDraft, oneScheduled, instagramOnlyDraft, done, scheduledBoth })
        {
            await InsertAsync(draft, isolated.Fixture);
        }

        Page<SocialDraftSummary> needsAction = await ListAsync(SocialDraftFilter.NeedsAction, PageRequest.Default, isolated.Fixture);
        Page<SocialDraftSummary> finished = await ListAsync(SocialDraftFilter.Done, PageRequest.Default, isolated.Fixture);

        Assert.Equal(
            new HashSet<Guid> { bothDraft.Id, oneScheduled.Id, instagramOnlyDraft.Id },
            needsAction.Items.Select(item => item.Id).ToHashSet());
        Assert.Equal(new[] { done.Id }, finished.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task UpdateContentAsync_CurrentVersion_ChangesCaptionsAndDateAndReturnsNewVersionAsync()
    {
        SocialDraft draft = await InsertNewAsync();

        Result<byte[]> result = await WithStoreAsync(store => store.UpdateContentAsync(
            draft.Id, "New FB", "New IG", new DateOnly(2027, 1, 2), draft.RowVersion, s_t0.AddHours(2), CancellationToken.None));

        Assert.True(result.IsSuccess);
        SocialDraftWithPhotos loaded = (await WithStoreAsync(store => store.GetAsync(draft.Id, CancellationToken.None))).Value;
        Assert.Equal("New FB", loaded.Draft.FacebookCaption);
        Assert.Equal("New IG", loaded.Draft.InstagramCaption);
        Assert.Equal(new DateOnly(2027, 1, 2), loaded.Draft.TargetDate);
        Assert.Equal(s_t0.AddHours(2), loaded.Draft.UpdatedAtUtc);
        Assert.Equal(loaded.Draft.RowVersion, result.Value);
        Assert.NotEqual(draft.RowVersion, result.Value);
        Assert.Equal(draft.FactsSnapshot, loaded.Draft.FactsSnapshot);
    }

    [Fact]
    public async Task UpdateContentAsync_StaleVersion_ReturnsStaleVersionAndChangesNothingAsync()
    {
        SocialDraft draft = await InsertNewAsync();
        byte[] original = draft.RowVersion;
        Assert.True((await WithStoreAsync(store => store.UpdateContentAsync(
            draft.Id, "First", "First", null, original, s_t0, CancellationToken.None))).IsSuccess);

        Result<byte[]> stale = await WithStoreAsync(store => store.UpdateContentAsync(
            draft.Id, "Second", "Second", null, original, s_t0, CancellationToken.None));

        Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
        SocialDraft loaded = (await WithStoreAsync(store => store.GetAsync(draft.Id, CancellationToken.None))).Value.Draft;
        Assert.Equal("First", loaded.FacebookCaption);
    }

    [Fact]
    public async Task UpdateContentAsync_UnknownDraft_ReturnsNotFoundAsync()
    {
        Result<byte[]> result = await WithStoreAsync(store => store.UpdateContentAsync(
            Guid.NewGuid(), "a", "b", null, [1, 2, 3], s_t0, CancellationToken.None));

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task UpdateChannelStatusAsync_ChangesOnlyTheChosenChannelAsync()
    {
        SocialDraft draft = await InsertNewAsync();
        DateTimeOffset changedAt = s_t0.AddHours(3);

        Result<byte[]> result = await WithStoreAsync(store => store.UpdateChannelStatusAsync(
            draft.Id,
            SocialChannel.Instagram,
            SocialChannelStatus.Published,
            "https://www.instagram.com/p/abc/",
            changedAt,
            draft.RowVersion,
            CancellationToken.None));

        Assert.True(result.IsSuccess);
        SocialDraft loaded = (await WithStoreAsync(store => store.GetAsync(draft.Id, CancellationToken.None))).Value.Draft;
        Assert.Equal(SocialChannelStatus.Published, loaded.InstagramStatus);
        Assert.Equal("https://www.instagram.com/p/abc/", loaded.InstagramPostUrl);
        Assert.Equal(changedAt, loaded.InstagramStatusChangedAtUtc);
        Assert.Equal(SocialChannelStatus.Draft, loaded.FacebookStatus);
        Assert.Null(loaded.FacebookPostUrl);
        Assert.Null(loaded.FacebookStatusChangedAtUtc);
        Assert.Equal(draft.FacebookCaption, loaded.FacebookCaption);
        Assert.Equal(draft.InstagramCaption, loaded.InstagramCaption);
    }

    [Fact]
    public async Task UpdateChannelStatusAsync_StaleVersion_ReturnsStaleVersionAsync()
    {
        SocialDraft draft = await InsertNewAsync();
        Assert.True((await WithStoreAsync(store => store.UpdateChannelStatusAsync(
            draft.Id, SocialChannel.Facebook, SocialChannelStatus.Scheduled, null, s_t0, draft.RowVersion, CancellationToken.None))).IsSuccess);

        Result<byte[]> stale = await WithStoreAsync(store => store.UpdateChannelStatusAsync(
            draft.Id, SocialChannel.Facebook, SocialChannelStatus.Published, null, s_t0, draft.RowVersion, CancellationToken.None));

        Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
    }

    [Fact]
    public async Task ReplaceContentAsync_ReplacesCaptionsAndSnapshotAndLeavesStatusAsync()
    {
        SocialDraft draft = await InsertNewAsync();

        Result<byte[]> result = await WithStoreAsync(store => store.ReplaceContentAsync(
            draft.Id, "Fresh FB", "Fresh IG", "{\"ProductName\":\"Fresh\"}", draft.RowVersion, s_t0.AddHours(4), CancellationToken.None));

        Assert.True(result.IsSuccess);
        SocialDraft loaded = (await WithStoreAsync(store => store.GetAsync(draft.Id, CancellationToken.None))).Value.Draft;
        Assert.Equal("Fresh FB", loaded.FacebookCaption);
        Assert.Equal("Fresh IG", loaded.InstagramCaption);
        Assert.Equal("{\"ProductName\":\"Fresh\"}", loaded.FactsSnapshot);
        Assert.Equal(SocialChannelStatus.Draft, loaded.FacebookStatus);
        Assert.Equal(draft.TargetDate, loaded.TargetDate);
    }

    [Fact]
    public async Task ReplaceContentAsync_StaleVersion_ReturnsStaleVersionAsync()
    {
        SocialDraft draft = await InsertNewAsync();

        Result<byte[]> stale = await WithStoreAsync(store => store.ReplaceContentAsync(
            draft.Id, "x", "y", "{}", [9, 9, 9, 9, 9, 9, 9, 9], s_t0, CancellationToken.None));

        Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
    }

    [Fact]
    public async Task AddPhotoAsync_AppendsAtTheEndAndLeavesTheDraftRowVersionAloneAsync()
    {
        SocialDraft draft = await InsertNewAsync();

        Result first = await WithStoreAsync(store => store.AddPhotoAsync(NewPhoto(draft.Id, sortOrder: 99), 10, CancellationToken.None));
        Result second = await WithStoreAsync(store => store.AddPhotoAsync(NewPhoto(draft.Id, sortOrder: 99), 10, CancellationToken.None));

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        SocialDraftWithPhotos loaded = (await WithStoreAsync(store => store.GetAsync(draft.Id, CancellationToken.None))).Value;
        Assert.Equal(s_firstTwo, loaded.Photos.Select(photo => photo.SortOrder));
        Assert.Equal(draft.RowVersion, loaded.Draft.RowVersion);
        Assert.Equal(2, (await WithStoreAsync(store => store.CountPhotosAsync(draft.Id, CancellationToken.None))).Value);
    }

    [Fact]
    public async Task AddPhotoAsync_AtTheLimit_ReturnsValidationAndStoresNothingAsync()
    {
        SocialDraft draft = await InsertNewAsync();
        for (int index = 0; index < 3; index++)
        {
            Assert.True((await WithStoreAsync(store => store.AddPhotoAsync(NewPhoto(draft.Id), 3, CancellationToken.None))).IsSuccess);
        }

        Result result = await WithStoreAsync(store => store.AddPhotoAsync(NewPhoto(draft.Id), 3, CancellationToken.None));

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(3, (await WithStoreAsync(store => store.CountPhotosAsync(draft.Id, CancellationToken.None))).Value);
    }

    [Fact]
    public async Task AddPhotoAsync_UnknownDraft_ReturnsNotFoundAsync()
    {
        Result result = await WithStoreAsync(store => store.AddPhotoAsync(NewPhoto(Guid.NewGuid()), 10, CancellationToken.None));

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task AddPhotoAsync_TwoSimultaneousAddsWithOneSlotLeft_OnlyOneSucceedsAsync()
    {
        SocialDraft draft = await InsertNewAsync();
        for (int index = 0; index < 9; index++)
        {
            Assert.True((await WithStoreAsync(store => store.AddPhotoAsync(NewPhoto(draft.Id), 10, CancellationToken.None))).IsSuccess);
        }

        Result[] results = await Task.WhenAll(
            Task.Run(() => WithStoreAsync(store => store.AddPhotoAsync(NewPhoto(draft.Id), 10, CancellationToken.None))),
            Task.Run(() => WithStoreAsync(store => store.AddPhotoAsync(NewPhoto(draft.Id), 10, CancellationToken.None))));

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Result rejected = Assert.Single(results, result => result.IsFailure);
        Assert.Equal(ErrorCode.Validation, rejected.Error.Code);
        SocialDraftWithPhotos loaded = (await WithStoreAsync(store => store.GetAsync(draft.Id, CancellationToken.None))).Value;
        Assert.Equal(10, loaded.Photos.Count);
        Assert.Equal(Enumerable.Range(0, 10), loaded.Photos.Select(photo => photo.SortOrder));
        Assert.Equal(draft.RowVersion, loaded.Draft.RowVersion);
    }

    [Fact]
    public async Task RemovePhotoAsync_MiddlePhoto_ClosesTheGapAsync()
    {
        (SocialDraft draft, SocialDraftPhoto[] photos) = await InsertWithPhotosAsync(4);

        Result result = await WithStoreAsync(store => store.RemovePhotoAsync(draft.Id, photos[1].Id, CancellationToken.None));

        Assert.True(result.IsSuccess);
        SocialDraftWithPhotos loaded = (await WithStoreAsync(store => store.GetAsync(draft.Id, CancellationToken.None))).Value;
        Assert.Equal(new[] { photos[0].Id, photos[2].Id, photos[3].Id }, loaded.Photos.Select(photo => photo.Id));
        Assert.Equal(s_firstThree, loaded.Photos.Select(photo => photo.SortOrder));
        Assert.Equal(draft.RowVersion, loaded.Draft.RowVersion);
    }

    [Fact]
    public async Task RemovePhotoAsync_PhotoOfAnotherDraft_ReturnsNotFoundAndKeepsItAsync()
    {
        (SocialDraft draft, SocialDraftPhoto[] photos) = await InsertWithPhotosAsync(1);
        SocialDraft other = await InsertNewAsync();

        Result result = await WithStoreAsync(store => store.RemovePhotoAsync(other.Id, photos[0].Id, CancellationToken.None));

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Equal(1, (await WithStoreAsync(store => store.CountPhotosAsync(draft.Id, CancellationToken.None))).Value);
    }

    [Fact]
    public async Task ReorderPhotosAsync_Permutation_WritesTheNewOrderAsync()
    {
        (SocialDraft draft, SocialDraftPhoto[] photos) = await InsertWithPhotosAsync(3);
        Guid[] requested = [photos[2].Id, photos[0].Id, photos[1].Id];

        Result result = await WithStoreAsync(store => store.ReorderPhotosAsync(draft.Id, requested, CancellationToken.None));

        Assert.True(result.IsSuccess);
        SocialDraftWithPhotos loaded = (await WithStoreAsync(store => store.GetAsync(draft.Id, CancellationToken.None))).Value;
        Assert.Equal(requested, loaded.Photos.Select(photo => photo.Id));
        Assert.Equal(s_firstThree, loaded.Photos.Select(photo => photo.SortOrder));
        Assert.Equal(draft.RowVersion, loaded.Draft.RowVersion);
    }

    [Fact]
    public async Task ReorderPhotosAsync_NotExactlyTheCurrentPhotos_ReturnsValidationAndChangesNothingAsync()
    {
        (SocialDraft draft, SocialDraftPhoto[] photos) = await InsertWithPhotosAsync(3);
        Guid[][] badRequests =
        [
            [photos[1].Id, photos[0].Id],
            [photos[1].Id, photos[0].Id, photos[2].Id, Guid.NewGuid()],
            [photos[1].Id, photos[0].Id, Guid.NewGuid()],
            [photos[1].Id, photos[1].Id, photos[0].Id],
        ];

        foreach (Guid[] request in badRequests)
        {
            Result result = await WithStoreAsync(store => store.ReorderPhotosAsync(draft.Id, request, CancellationToken.None));

            Assert.Equal(ErrorCode.Validation, result.Error.Code);
        }

        SocialDraftWithPhotos loaded = (await WithStoreAsync(store => store.GetAsync(draft.Id, CancellationToken.None))).Value;
        Assert.Equal(photos.Select(photo => photo.Id), loaded.Photos.Select(photo => photo.Id));
    }

    [Fact]
    public async Task ReorderPhotosAsync_UnknownDraft_ReturnsNotFoundAsync()
    {
        Result result = await WithStoreAsync(store => store.ReorderPhotosAsync(Guid.NewGuid(), [], CancellationToken.None));

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task InsertAsync_CanceledToken_ThrowsAsync()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WithStoreAsync(store => store.InsertAsync(NewDraft(), cancellation.Token)));
    }

    private static SocialDraft NewDraft(DateOnly? date = null, DateTimeOffset? updated = null) => new()
    {
        Id = Guid.NewGuid(),
        SourceType = SocialSourceType.Event,
        SourceId = Guid.NewGuid(),
        Template = SocialTemplate.MarketAnnouncement,
        SourceLabel = "Cherry cutting board",
        TargetDate = date,
        FacebookCaption = "Facebook caption",
        InstagramCaption = "Instagram caption",
        FactsSnapshot = "{\"EventName\":\"Holiday Market\"}",
        CreatedAtUtc = s_t0,
        UpdatedAtUtc = updated ?? s_t0,
    };

    private static SocialDraftPhoto NewPhoto(Guid draftId, int sortOrder = 0) => new()
    {
        Id = Guid.NewGuid(),
        SocialDraftId = draftId,
        SortOrder = sortOrder,
        StorageKey = Guid.NewGuid().ToString("N"),
        MimeType = "image/jpeg",
        SizeBytes = 1024,
        Checksum = new string('a', 64),
        CreatedAtUtc = s_t0,
        UpdatedAtUtc = s_t0,
    };

    private async Task<SocialDraft> InsertNewAsync()
    {
        SocialDraft draft = NewDraft();
        await InsertAsync(draft);
        return await ReloadAsync(draft);
    }

    private async Task<(SocialDraft Draft, SocialDraftPhoto[] Photos)> InsertWithPhotosAsync(int count)
    {
        SocialDraft draft = await InsertNewAsync();
        SocialDraftPhoto[] photos = [.. Enumerable.Range(0, count).Select(_ => NewPhoto(draft.Id))];
        foreach (SocialDraftPhoto photo in photos)
        {
            Assert.True((await WithStoreAsync(store => store.AddPhotoAsync(photo, 10, CancellationToken.None))).IsSuccess);
        }

        return (draft, photos);
    }

    private async Task InsertAsync(SocialDraft draft, SqlServerDatabaseFixture? database = null)
    {
        Result result = await WithStoreAsync(store => store.InsertAsync(draft, CancellationToken.None), database);
        Assert.True(result.IsSuccess);
    }

    private async Task<SocialDraft> ReloadAsync(SocialDraft draft)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await context.SocialDrafts.AsNoTracking().SingleAsync(item => item.Id == draft.Id);
    }

    private async Task<Page<SocialDraftSummary>> ListAsync(SocialDraftFilter filter, PageRequest page, SqlServerDatabaseFixture database)
    {
        Result<Page<SocialDraftSummary>> result = await WithStoreAsync(
            store => store.ListAsync(filter, page, CancellationToken.None),
            database);
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    private async Task<T> WithStoreAsync<T>(Func<EfSocialDraftStore, Task<T>> action, SqlServerDatabaseFixture? database = null)
    {
        await using PenguinPlankDbContext context = (database ?? _fixture).CreateContext();
        var store = new EfSocialDraftStore(context, new EfConcurrentUpdateExecutor(context), new EfTransactionRunner(context));
        return await action(store);
    }

    private sealed class IsolatedDatabase : IAsyncDisposable
    {
        private IsolatedDatabase(SqlServerDatabaseFixture fixture)
        {
            Fixture = fixture;
        }

        public SqlServerDatabaseFixture Fixture { get; }

        public static async Task<IsolatedDatabase> CreateAsync()
        {
            var fixture = new SqlServerDatabaseFixture();
            await fixture.InitializeAsync();
            return new IsolatedDatabase(fixture);
        }

        public async ValueTask DisposeAsync() => await Fixture.DisposeAsync();
    }
}
