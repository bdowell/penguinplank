using IntegrationTests.Persistence;
using Microsoft.Extensions.Options;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Application.Media;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Media;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Marketing;
using PenguinPlank.Infrastructure.Media;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Marketing;

/// <summary>Library photo eligibility and bytes against real SQL Server and a temporary media folder.</summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class EfSocialLibraryPhotoReaderTests : IDisposable
{
    private static readonly byte[] s_jpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];

    private readonly SqlServerDatabaseFixture _fixture;
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"pp-social-library-{Guid.NewGuid():N}");

    public EfSocialLibraryPhotoReaderTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task ListEligibleAsync_Event_ReturnsLinkedImagesInJoinOrderAsync()
    {
        var marketEvent = SocialSeed.NewEvent();
        var otherEvent = SocialSeed.NewEvent("Other");
        MediaAsset second = SocialSeed.NewAsset("image/png", "second");
        MediaAsset first = SocialSeed.NewAsset("image/webp");
        MediaAsset gif = SocialSeed.NewAsset("image/gif");
        MediaAsset video = SocialSeed.NewAsset("video/mp4");
        MediaAsset elsewhere = SocialSeed.NewAsset("image/jpeg");
        await SaveAsync(marketEvent, otherEvent, second, first, gif, video, elsewhere);
        await SaveAsync(
            new EventMedia { EventId = marketEvent.Id, MediaAssetId = second.Id, SortOrder = 5 },
            new EventMedia { EventId = marketEvent.Id, MediaAssetId = first.Id, SortOrder = 1 },
            new EventMedia { EventId = marketEvent.Id, MediaAssetId = gif.Id, SortOrder = 0 },
            new EventMedia { EventId = marketEvent.Id, MediaAssetId = video.Id, SortOrder = 0 },
            new EventMedia { EventId = otherEvent.Id, MediaAssetId = elsewhere.Id, SortOrder = 0 });

        IReadOnlyList<SocialLibraryPhoto> photos = await ListAsync(SocialSourceType.Event, marketEvent.Id);

        Assert.Equal(new[] { first.Id, second.Id }, photos.Select(photo => photo.MediaAssetId));
        SocialLibraryPhoto described = photos[1];
        Assert.Equal("second", described.Caption);
        Assert.Equal("image/png", described.MimeType);
        Assert.Equal(2048, described.SizeBytes);
        Assert.Equal(new string('b', 64), described.Checksum);
    }

    [Fact]
    public async Task ListEligibleAsync_ProductVariantAndBatch_UseTheRightOwnersAsync()
    {
        Product product = SocialSeed.NewProduct();
        Product otherProduct = SocialSeed.NewProduct("Other");
        ProductVariant variant = SocialSeed.NewVariant(product.Id);
        ProductVariant siblingVariant = SocialSeed.NewVariant(product.Id);
        ProductVariant otherVariant = SocialSeed.NewVariant(otherProduct.Id);
        MediaAsset productPhoto = SocialSeed.NewAsset("image/jpeg");
        MediaAsset variantPhoto = SocialSeed.NewAsset("image/png");
        MediaAsset siblingPhoto = SocialSeed.NewAsset("image/jpeg");
        MediaAsset otherProductPhoto = SocialSeed.NewAsset("image/jpeg");
        MediaAsset otherVariantPhoto = SocialSeed.NewAsset("image/jpeg");
        MediaAsset productGif = SocialSeed.NewAsset("image/gif");
        MediaAsset productVideo = SocialSeed.NewAsset("video/quicktime");
        ProductionWorkflow workflow = SocialSeed.NewWorkflow();
        ProductionBatch batch = SocialSeed.NewBatch(workflow.Id, variant.Id);
        await SaveAsync(product, otherProduct, workflow);
        await SaveAsync(variant, siblingVariant, otherVariant, productPhoto, variantPhoto, siblingPhoto, otherProductPhoto, otherVariantPhoto, productGif, productVideo);
        await SaveAsync(
            batch,
            new ProductMedia { OwnerId = product.Id, MediaAssetId = productPhoto.Id, SortOrder = 2 },
            new ProductMedia { OwnerId = product.Id, MediaAssetId = productGif.Id, SortOrder = 0 },
            new ProductMedia { OwnerId = product.Id, MediaAssetId = productVideo.Id, SortOrder = 0 },
            new ProductMedia { OwnerId = otherProduct.Id, MediaAssetId = otherProductPhoto.Id, SortOrder = 0 },
            new VariantMedia { OwnerId = variant.Id, MediaAssetId = variantPhoto.Id, SortOrder = 1 },
            new VariantMedia { OwnerId = siblingVariant.Id, MediaAssetId = siblingPhoto.Id, SortOrder = 0 },
            new VariantMedia { OwnerId = otherVariant.Id, MediaAssetId = otherVariantPhoto.Id, SortOrder = 0 });

        IReadOnlyList<SocialLibraryPhoto> productOnly = await ListAsync(SocialSourceType.Product, product.Id);
        IReadOnlyList<SocialLibraryPhoto> productWithVariant = await ListAsync(SocialSourceType.Product, product.Id, variant.Id);
        IReadOnlyList<SocialLibraryPhoto> variantSource = await ListAsync(SocialSourceType.Variant, variant.Id);
        IReadOnlyList<SocialLibraryPhoto> batchSource = await ListAsync(SocialSourceType.Batch, batch.Id);

        Assert.Equal(new[] { productPhoto.Id }, productOnly.Select(photo => photo.MediaAssetId));
        Assert.Equal(new[] { variantPhoto.Id, productPhoto.Id }, productWithVariant.Select(photo => photo.MediaAssetId));
        Assert.Equal(new[] { variantPhoto.Id, productPhoto.Id }, variantSource.Select(photo => photo.MediaAssetId));
        Assert.Equal(new[] { variantPhoto.Id, productPhoto.Id }, batchSource.Select(photo => photo.MediaAssetId));
    }

    [Fact]
    public async Task ListEligibleAsync_AssetLinkedToProductAndVariant_AppearsOnceAsync()
    {
        Product product = SocialSeed.NewProduct();
        ProductVariant variant = SocialSeed.NewVariant(product.Id);
        MediaAsset shared = SocialSeed.NewAsset("image/jpeg");
        await SaveAsync(product, shared);
        await SaveAsync(
            variant,
            new ProductMedia { OwnerId = product.Id, MediaAssetId = shared.Id, SortOrder = 0 });
        await SaveAsync(new VariantMedia { OwnerId = variant.Id, MediaAssetId = shared.Id, SortOrder = 0 });

        IReadOnlyList<SocialLibraryPhoto> photos = await ListAsync(SocialSourceType.Variant, variant.Id);

        Assert.Equal(new[] { shared.Id }, photos.Select(photo => photo.MediaAssetId));
    }

    [Fact]
    public async Task ListEligibleAsync_ProductWithAnotherProductsVariant_ReturnsValidationAsync()
    {
        Product product = SocialSeed.NewProduct();
        Product other = SocialSeed.NewProduct("Other");
        ProductVariant otherVariant = SocialSeed.NewVariant(other.Id);
        await SaveAsync(product, other);
        await SaveAsync(otherVariant);

        Result<IReadOnlyList<SocialLibraryPhoto>> result = await ListResultAsync(SocialSourceType.Product, product.Id, otherVariant.Id);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(SocialSourceType.Event)]
    [InlineData(SocialSourceType.Product)]
    [InlineData(SocialSourceType.Variant)]
    [InlineData(SocialSourceType.Batch)]
    public async Task ListEligibleAsync_MissingSource_ReturnsEmptyListAsync(SocialSourceType type)
    {
        IReadOnlyList<SocialLibraryPhoto> photos = await ListAsync(type, Guid.NewGuid());

        Assert.Empty(photos);
    }

    [Fact]
    public async Task OpenAsync_ImageAsset_StreamsBytesWithTheAssetMimeTypeAsync()
    {
        MediaAsset asset = await SaveStoredAssetAsync("image/jpeg", s_jpegBytes);

        using MediaContent content = await OpenAsync(asset.Id);

        using var copy = new MemoryStream();
        await content.Stream.CopyToAsync(copy);
        Assert.Equal(s_jpegBytes, copy.ToArray());
        Assert.Equal("image/jpeg", content.ContentType);
        Assert.Equal(s_jpegBytes.Length, content.SizeBytes);
    }

    [Fact]
    public async Task OpenAsync_NonImageAsset_ReturnsNotFoundAsync()
    {
        MediaAsset video = await SaveStoredAssetAsync("video/mp4", s_jpegBytes);

        Result<MediaContent> result = await OpenResultAsync(video.Id);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task OpenAsync_UnknownAsset_ReturnsNotFoundAsync()
    {
        Result<MediaContent> result = await OpenResultAsync(Guid.NewGuid());

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task OpenAsync_AssetWhoseFileIsMissing_ReturnsNotFoundAsync()
    {
        MediaAsset asset = SocialSeed.NewAsset("image/png");
        asset.StorageKey = Guid.NewGuid().ToString("N");
        await SaveAsync(asset);

        Result<MediaContent> result = await OpenResultAsync(asset.Id);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    private async Task<MediaAsset> SaveStoredAssetAsync(string mimeType, byte[] bytes)
    {
        string key = Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(_root);
        await File.WriteAllBytesAsync(Path.Combine(_root, key), bytes);
        MediaAsset asset = SocialSeed.NewAsset(mimeType);
        asset.StorageKey = key;
        asset.SizeBytes = bytes.Length;
        await SaveAsync(asset);
        return asset;
    }

    private async Task<IReadOnlyList<SocialLibraryPhoto>> ListAsync(SocialSourceType type, Guid id, Guid? variantId = null)
    {
        Result<IReadOnlyList<SocialLibraryPhoto>> result = await ListResultAsync(type, id, variantId);
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    private async Task<Result<IReadOnlyList<SocialLibraryPhoto>>> ListResultAsync(SocialSourceType type, Guid id, Guid? variantId = null)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await NewReader(context).ListEligibleAsync(type, id, variantId, CancellationToken.None);
    }

    private async Task<MediaContent> OpenAsync(Guid assetId)
    {
        Result<MediaContent> result = await OpenResultAsync(assetId);
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    private async Task<Result<MediaContent>> OpenResultAsync(Guid assetId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await NewReader(context).OpenAsync(assetId, CancellationToken.None);
    }

    private EfSocialLibraryPhotoReader NewReader(PenguinPlankDbContext context) =>
        new(context, new LocalFileStore(Options.Create(new FileStoreOptions { RootPath = _root }), new GuidStorageKeyGenerator()));

    private async Task SaveAsync(params object[] entities)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        foreach (object entity in entities)
        {
            context.Add(entity);
        }

        await context.SaveChangesAsync();
    }
}
