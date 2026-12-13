using System.Buffers.Binary;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Application.Media;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Media;
using UnitTests.Markets;

namespace UnitTests.Marketing;

/// <summary>An in-memory draft store with row versions, so stale-version and "untouched" rules can be observed.</summary>
internal sealed class FakeSocialDraftStore : ISocialDraftStore
{
    private long _version;

    public Dictionary<Guid, SocialDraft> Drafts { get; } = [];

    public Dictionary<Guid, List<SocialDraftPhoto>> Photos { get; } = [];

    public int InsertCalls { get; private set; }

    public int DraftRowWrites { get; private set; }

    public int CountCalls { get; private set; }

    public SocialDraftFilter? LastFilter { get; private set; }

    public PageRequest? LastPage { get; private set; }

    public Result? AddPhotoFailure { get; set; }

    public SocialDraft Seed(SocialDraft draft)
    {
        draft.RowVersion = NextVersion();
        Drafts[draft.Id] = Copy(draft);
        Photos[draft.Id] = [];
        return draft;
    }

    public SocialDraftPhoto SeedPhoto(Guid draftId, Guid? mediaAssetId, string? storageKey, string mimeType = "image/jpeg")
    {
        var photo = new SocialDraftPhoto
        {
            Id = Guid.NewGuid(),
            SocialDraftId = draftId,
            SortOrder = Photos[draftId].Count,
            MediaAssetId = mediaAssetId,
            StorageKey = storageKey,
            MimeType = mimeType,
            SizeBytes = 10,
            Checksum = "abc",
        };
        Photos[draftId].Add(photo);
        return photo;
    }

    public IReadOnlyList<SocialDraftPhoto> OrderedPhotos(Guid draftId) => [.. Photos[draftId].OrderBy(photo => photo.SortOrder)];

    public Task<Result<Page<SocialDraftSummary>>> ListAsync(SocialDraftFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        LastPage = page;
        IEnumerable<SocialDraftSummary> items = Drafts.Values.Select(draft => new SocialDraftSummary(
            draft.Id, draft.SourceType, draft.SourceLabel, draft.Template, draft.TargetDate, draft.FacebookStatus, draft.InstagramStatus, draft.UpdatedAtUtc));
        return Task.FromResult(Result.Success(Page.Create(items, Drafts.Count, page)));
    }

    public Task<Result<SocialDraftWithPhotos>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!Drafts.TryGetValue(id, out SocialDraft? draft))
        {
            return Task.FromResult(Result.Failure<SocialDraftWithPhotos>(ErrorCode.NotFound, "The draft was not found."));
        }

        IReadOnlyList<SocialDraftPhoto> photos = [.. OrderedPhotos(id).Select(Copy)];
        return Task.FromResult(Result.Success(new SocialDraftWithPhotos(Copy(draft), photos)));
    }

    public Task<Result> InsertAsync(SocialDraft draft, CancellationToken cancellationToken)
    {
        InsertCalls++;
        draft.RowVersion = NextVersion();
        Drafts[draft.Id] = Copy(draft);
        Photos[draft.Id] = [];
        return Task.FromResult(Result.Success());
    }

    public Task<Result<byte[]>> UpdateContentAsync(
        Guid id,
        string facebookCaption,
        string instagramCaption,
        DateOnly? targetDate,
        byte[] expectedVersion,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(Write(id, expectedVersion, updatedAtUtc, draft =>
        {
            draft.FacebookCaption = facebookCaption;
            draft.InstagramCaption = instagramCaption;
            draft.TargetDate = targetDate;
        }));
    }

    public Task<Result<byte[]>> UpdateChannelStatusAsync(
        Guid id,
        SocialChannel channel,
        SocialChannelStatus status,
        string? postUrl,
        DateTimeOffset changedAtUtc,
        byte[] expectedVersion,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(Write(id, expectedVersion, changedAtUtc, draft =>
        {
            if (channel == SocialChannel.Facebook)
            {
                draft.FacebookStatus = status;
                draft.FacebookPostUrl = postUrl;
                draft.FacebookStatusChangedAtUtc = changedAtUtc;
            }
            else
            {
                draft.InstagramStatus = status;
                draft.InstagramPostUrl = postUrl;
                draft.InstagramStatusChangedAtUtc = changedAtUtc;
            }
        }));
    }

    public Task<Result<byte[]>> ReplaceContentAsync(
        Guid id,
        string facebookCaption,
        string instagramCaption,
        string factsSnapshot,
        byte[] expectedVersion,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(Write(id, expectedVersion, updatedAtUtc, draft =>
        {
            draft.FacebookCaption = facebookCaption;
            draft.InstagramCaption = instagramCaption;
            draft.FactsSnapshot = factsSnapshot;
        }));
    }

    public Task<Result<int>> CountPhotosAsync(Guid draftId, CancellationToken cancellationToken)
    {
        CountCalls++;
        return Task.FromResult(Result.Success(Photos[draftId].Count));
    }

    public Task<Result> AddPhotoAsync(SocialDraftPhoto photo, int maxPhotos, CancellationToken cancellationToken)
    {
        if (AddPhotoFailure is { } failure)
        {
            return Task.FromResult(failure);
        }

        List<SocialDraftPhoto> rows = Photos[photo.SocialDraftId];
        if (rows.Count >= maxPhotos)
        {
            return Task.FromResult(Result.Failure(ErrorCode.Validation, "A draft can hold at most 10 photos."));
        }

        rows.Add(Copy(photo));
        return Task.FromResult(Result.Success());
    }

    public Task<Result> RemovePhotoAsync(Guid draftId, Guid photoId, CancellationToken cancellationToken)
    {
        List<SocialDraftPhoto> rows = Photos[draftId];
        if (rows.RemoveAll(photo => photo.Id == photoId) == 0)
        {
            return Task.FromResult(Result.Failure(ErrorCode.NotFound, "The photo is not on this draft."));
        }

        int order = 0;
        foreach (SocialDraftPhoto photo in rows.OrderBy(row => row.SortOrder))
        {
            photo.SortOrder = order++;
        }

        return Task.FromResult(Result.Success());
    }

    public Task<Result> ReorderPhotosAsync(Guid draftId, IReadOnlyList<Guid> orderedPhotoIds, CancellationToken cancellationToken)
    {
        List<SocialDraftPhoto> rows = Photos[draftId];
        for (int index = 0; index < orderedPhotoIds.Count; index++)
        {
            rows.Single(photo => photo.Id == orderedPhotoIds[index]).SortOrder = index;
        }

        return Task.FromResult(Result.Success());
    }

    public static SocialDraft Copy(SocialDraft source) => new()
    {
        Id = source.Id,
        CreatedAtUtc = source.CreatedAtUtc,
        UpdatedAtUtc = source.UpdatedAtUtc,
        RowVersion = [.. source.RowVersion],
        SourceType = source.SourceType,
        SourceId = source.SourceId,
        VariantId = source.VariantId,
        Template = source.Template,
        SourceLabel = source.SourceLabel,
        TargetDate = source.TargetDate,
        FacebookCaption = source.FacebookCaption,
        InstagramCaption = source.InstagramCaption,
        FacebookStatus = source.FacebookStatus,
        InstagramStatus = source.InstagramStatus,
        FacebookPostUrl = source.FacebookPostUrl,
        InstagramPostUrl = source.InstagramPostUrl,
        FacebookStatusChangedAtUtc = source.FacebookStatusChangedAtUtc,
        InstagramStatusChangedAtUtc = source.InstagramStatusChangedAtUtc,
        FactsSnapshot = source.FactsSnapshot,
    };

    private static SocialDraftPhoto Copy(SocialDraftPhoto source) => new()
    {
        Id = source.Id,
        CreatedAtUtc = source.CreatedAtUtc,
        UpdatedAtUtc = source.UpdatedAtUtc,
        SocialDraftId = source.SocialDraftId,
        SortOrder = source.SortOrder,
        MediaAssetId = source.MediaAssetId,
        StorageKey = source.StorageKey,
        MimeType = source.MimeType,
        SizeBytes = source.SizeBytes,
        Checksum = source.Checksum,
    };

    private byte[] NextVersion()
    {
        byte[] version = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(version, ++_version);
        return version;
    }

    private Result<byte[]> Write(Guid id, byte[] expectedVersion, DateTimeOffset updatedAtUtc, Action<SocialDraft> change)
    {
        if (!Drafts.TryGetValue(id, out SocialDraft? draft))
        {
            return Result.Failure<byte[]>(ErrorCode.NotFound, "The draft was not found.");
        }

        if (!ETag.Matches(draft.RowVersion, expectedVersion))
        {
            return Result.Failure<byte[]>(ErrorCode.StaleVersion, "The draft changed. Reload it.");
        }

        change(draft);
        draft.UpdatedAtUtc = updatedAtUtc;
        draft.RowVersion = NextVersion();
        DraftRowWrites++;
        return Result.Success<byte[]>([.. draft.RowVersion]);
    }
}

/// <summary>A source reader backed by a dictionary. Validates that a chosen product variant belongs to the product.</summary>
internal sealed class FakeSocialSourceReader : ISocialSourceReader
{
    private readonly Dictionary<(SocialSourceType Type, Guid Id), SocialSourceInfo> _sources = [];

    public int ReadCalls { get; private set; }

    public Dictionary<Guid, HashSet<Guid>> ProductVariants { get; } = [];

    /// <summary>When set, the reader answers with this variant whatever was asked (a misbehaving reader).</summary>
    public Guid? OverrideVariantId { get; set; }

    public void Set(SocialSourceType type, Guid id, SocialSourceInfo info) => _sources[(type, id)] = info;

    public void Remove(SocialSourceType type, Guid id) => _sources.Remove((type, id));

    public Task<Result<SocialSourceInfo>> ReadAsync(
        SocialSourceType sourceType, Guid sourceId, Guid? variantId, CancellationToken cancellationToken)
    {
        ReadCalls++;
        if (!_sources.TryGetValue((sourceType, sourceId), out SocialSourceInfo? info))
        {
            return Task.FromResult(Result.Failure<SocialSourceInfo>(ErrorCode.NotFound, "The source was not found."));
        }

        if (sourceType == SocialSourceType.Product && variantId is { } variant
            && !(ProductVariants.TryGetValue(sourceId, out HashSet<Guid>? variants) && variants.Contains(variant)))
        {
            return Task.FromResult(Result.Failure<SocialSourceInfo>(ErrorCode.Validation, "That variant does not belong to this product."));
        }

        Guid? answeredVariant = OverrideVariantId ?? variantId;
        return Task.FromResult(Result.Success(sourceType == SocialSourceType.Product ? info with { VariantId = answeredVariant } : info));
    }
}

internal sealed class FakeSocialLibraryPhotoReader : ISocialLibraryPhotoReader
{
    public List<SocialLibraryPhoto> Eligible { get; } = [];

    public List<Guid> Opened { get; } = [];

    public int ListCalls { get; private set; }

    public Task<Result<IReadOnlyList<SocialLibraryPhoto>>> ListEligibleAsync(
        SocialSourceType sourceType, Guid sourceId, Guid? variantId, CancellationToken cancellationToken)
    {
        ListCalls++;
        return Task.FromResult(Result.Success<IReadOnlyList<SocialLibraryPhoto>>([.. Eligible]));
    }

    public Task<Result<MediaContent>> OpenAsync(Guid mediaAssetId, CancellationToken cancellationToken)
    {
        Opened.Add(mediaAssetId);
        return Task.FromResult(Result.Success(new MediaContent(new MemoryStream([1, 2, 3]), "image/jpeg", 3)));
    }
}

internal sealed class FakeSocialPhotoStore : ISocialPhotoStore
{
    private int _next;

    public List<string> Saved { get; } = [];

    public List<string> Deleted { get; } = [];

    public List<string> Opened { get; } = [];

    public Result<StoredMedia>? SaveFailure { get; set; }

    public int Calls { get; private set; }

    public Task<Result<StoredMedia>> SaveAsync(MediaUpload upload, CancellationToken cancellationToken)
    {
        Calls++;
        if (SaveFailure is { } failure)
        {
            return Task.FromResult(failure);
        }

        string key = $"key-{++_next}";
        Saved.Add(key);
        return Task.FromResult(Result.Success(new StoredMedia(new StorageKey(key), upload.ClaimedContentType, 10, MediaCategory.Image, "checksum")));
    }

    public Task<Result<MediaContent>> OpenAsync(StorageKey key, CancellationToken cancellationToken)
    {
        Calls++;
        Opened.Add(key.Value);
        return Task.FromResult(Result.Success(new MediaContent(new MemoryStream([4, 5]), "image/png", 2)));
    }

    public Task<Result> DeleteAsync(StorageKey key, CancellationToken cancellationToken)
    {
        Calls++;
        Deleted.Add(key.Value);
        return Task.FromResult(Result.Success());
    }
}

internal sealed class FakeFulfillmentStockReader : IFulfillmentStockReader
{
    public VariantFulfillmentStock? Item { get; set; }

    public Exception? Failure { get; set; }

    public int Calls { get; private set; }

    public Task<FulfillmentStockSnapshot> ReadAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken)
    {
        Calls++;
        if (Failure is not null)
        {
            throw Failure;
        }

        IReadOnlyList<VariantFulfillmentStock> items = Item is null ? [] : [Item];
        return Task.FromResult(new FulfillmentStockSnapshot([], items));
    }
}

internal sealed class FakeInventoryReader : IInventoryReader
{
    public Result<int> Available { get; set; } = Result.Success(0);

    public Exception? Failure { get; set; }

    public int Calls { get; private set; }

    public Task<Result<int>> GetAvailableQuantityAsync(Guid variantId, CancellationToken cancellationToken)
    {
        Calls++;
        if (Failure is not null)
        {
            throw Failure;
        }

        return Task.FromResult(Available);
    }

    public Task<Result<Page<InventoryBalanceView>>> ListBalancesAsync(
        InventoryBalanceQuery query, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Guid?> GetWorkshopLocationIdAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<Page<InventoryMovementView>>> ListMovementsAsync(
        InventoryMovementQuery query, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<int>> ReplayBalanceAsync(
        Guid variantId, Guid locationId, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();
}

internal sealed class SequentialIdentifierGenerator : IIdentifierGenerator
{
    private int _next;

    public Guid NewId() => new(++_next, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]);
}

/// <summary>Wires a <see cref="SocialDraftService"/> to fakes and a fixed clock.</summary>
internal sealed class SocialPlannerHarness
{
    public static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    public static readonly ActorContext Owner = new(Guid.NewGuid(), Role.Owner);

    public static readonly ActorContext Staff = new(Guid.NewGuid(), Role.Staff);

    public SocialPlannerHarness()
    {
        Clock = new FakeTimeProvider(Now);
        Availability = new SocialAvailabilityService(Stock, Inventory, Clock, new SocialPlannerOptions());
        Service = new SocialDraftService(
            Drafts,
            Sources,
            Library,
            Photos,
            Availability,
            new IdempotencyPipeline(new StockTestIdempotencyStore()),
            new SequentialIdentifierGenerator(),
            Clock);
    }

    public FakeTimeProvider Clock { get; }

    public FakeSocialDraftStore Drafts { get; } = new();

    public FakeSocialSourceReader Sources { get; } = new();

    public FakeSocialLibraryPhotoReader Library { get; } = new();

    public FakeSocialPhotoStore Photos { get; } = new();

    public FakeFulfillmentStockReader Stock { get; } = new();

    public FakeInventoryReader Inventory { get; } = new();

    public SocialAvailabilityService Availability { get; }

    public SocialDraftService Service { get; }

    public static SocialPublicFacts EventFacts(string name = "Holiday Market") => new(
        EventName: name,
        EventStartLocal: new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Unspecified),
        EventEndLocal: new DateTime(2026, 12, 12, 16, 0, 0, DateTimeKind.Unspecified),
        EventTimezone: "America/Chicago",
        EventVenue: "Town Hall",
        EventAddress: "1 Main St");

    public static SocialPublicFacts ProductFacts(string name = "Cherry Cutting Board") =>
        new(ProductName: name, StorefrontUrl: "https://shop.example.com/boards");

    public Guid AddEvent(string name = "Holiday Market")
    {
        Guid id = Guid.NewGuid();
        Sources.Set(SocialSourceType.Event, id, new SocialSourceInfo(EventFacts(name), name, new DateOnly(2026, 12, 12), null));
        return id;
    }

    public (Guid ProductId, Guid VariantId) AddProduct(string name = "Cherry Cutting Board")
    {
        Guid productId = Guid.NewGuid();
        Guid variantId = Guid.NewGuid();
        Sources.Set(SocialSourceType.Product, productId, new SocialSourceInfo(ProductFacts(name), name, null, null));
        Sources.ProductVariants[productId] = [variantId];
        return (productId, variantId);
    }

    public void SetShopify(Guid variantId, int? available, StockUnknownReason reason = StockUnknownReason.None, TimeSpan? age = null)
    {
        Stock.Item = new VariantFulfillmentStock(variantId, available, reason, Now - (age ?? TimeSpan.FromHours(1)));
    }

    public SocialDraft SeedDraft(
        SocialSourceType sourceType = SocialSourceType.Event,
        SocialTemplate template = SocialTemplate.MarketAnnouncement,
        Guid? sourceId = null,
        SocialPublicFacts? snapshot = null)
    {
        var draft = new SocialDraft
        {
            Id = Guid.NewGuid(),
            SourceType = sourceType,
            SourceId = sourceId ?? Guid.NewGuid(),
            Template = template,
            SourceLabel = "Holiday Market",
            TargetDate = new DateOnly(2026, 12, 12),
            FacebookCaption = "fb text",
            InstagramCaption = "ig text",
            FacebookStatus = SocialChannelStatus.Scheduled,
            InstagramStatus = SocialChannelStatus.Published,
            FacebookPostUrl = "https://facebook.com/p/1",
            InstagramPostUrl = "https://instagram.com/p/1",
            FacebookStatusChangedAtUtc = Now.AddDays(-2),
            InstagramStatusChangedAtUtc = Now.AddDays(-1),
            FactsSnapshot = SocialFactsSnapshotSerializer.Serialize(snapshot ?? EventFacts()),
            CreatedAtUtc = Now.AddDays(-3),
            UpdatedAtUtc = Now.AddDays(-3),
        };
        return Drafts.Seed(draft);
    }

    public static MediaUpload Upload(string contentType = "image/jpeg", long size = 10) =>
        new(contentType, size, new MemoryStream([1, 2, 3]), "IMG_0001.jpg");
}
