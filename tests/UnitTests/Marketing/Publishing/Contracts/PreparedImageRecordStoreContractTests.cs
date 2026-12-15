using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>Store-agnostic contract of <see cref="IPreparedImageRecordStore"/>, the writer of the prepared-image database record.</summary>
public abstract class PreparedImageRecordStoreContractTests
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    protected abstract IPublishingStoreHarness CreateHarness();

    [Fact]
    public async Task AddAsync_NewImage_StoresTheFactsUnpurgedAndReadsThemBackAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        NewPreparedImageRecord image = NewImage();

        Result<PreparedImageRecord> result = await harness.ImageRecords.AddAsync(image, CancellationToken.None);

        Assert.True(result.IsSuccess);
        PreparedImageRecord stored = Assert.IsType<PreparedImageRecord>(await harness.Images.GetAsync(image.ImageId, CancellationToken.None));
        Assert.Equal(image.Sha256, stored.Sha256);
        Assert.Equal(image.SizeBytes, stored.SizeBytes);
        Assert.Equal(image.Width, stored.Width);
        Assert.Equal(image.Height, stored.Height);
        Assert.Equal(image.SourcePhotoId, stored.SourcePhotoId);
        Assert.Equal(image.CreatedAtUtc, stored.CreatedAtUtc);
        Assert.False(stored.IsPurged);
    }

    [Fact]
    public async Task AddAsync_DuplicateImageId_IsRefusedAndTheFirstRecordIsKeptAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        NewPreparedImageRecord first = NewImage();
        NewPreparedImageRecord second = NewImage(first.ImageId);
        Assert.True((await harness.ImageRecords.AddAsync(first, CancellationToken.None)).IsSuccess);

        Result<PreparedImageRecord> result = await harness.ImageRecords.AddAsync(second, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(first.Sha256, (await harness.Images.GetAsync(first.ImageId, CancellationToken.None))!.Sha256);
    }

    [Fact]
    public async Task AddAsync_DuplicateStorageKey_IsRefusedAndNoRecordIsCreatedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        NewPreparedImageRecord first = NewImage();
        NewPreparedImageRecord second = NewImage(storageKey: first.StorageKey);
        Assert.True((await harness.ImageRecords.AddAsync(first, CancellationToken.None)).IsSuccess);

        Result<PreparedImageRecord> result = await harness.ImageRecords.AddAsync(second, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Null(await harness.Images.GetAsync(second.ImageId, CancellationToken.None));
    }

    [Fact]
    public void NewPreparedImageRecord_NonJpegOrNonPositiveFacts_AreRefused()
    {
        string hash = new('a', 64);
        Assert.Throws<ArgumentException>(() => new NewPreparedImageRecord(Guid.NewGuid(), "k", hash, "image/png", 1, 1, 1, Guid.NewGuid(), s_now));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NewPreparedImageRecord(Guid.NewGuid(), "k", hash, "image/jpeg", 0, 1, 1, Guid.NewGuid(), s_now));
        Assert.Throws<ArgumentException>(() => new NewPreparedImageRecord(Guid.NewGuid(), "k", "xyz", "image/jpeg", 1, 1, 1, Guid.NewGuid(), s_now));
        Assert.Throws<ArgumentException>(() => new NewPreparedImageRecord(Guid.Empty, "k", hash, "image/jpeg", 1, 1, 1, Guid.NewGuid(), s_now));
    }

    private static NewPreparedImageRecord NewImage(Guid? imageId = null, string? storageKey = null) =>
        new(
            imageId ?? Guid.NewGuid(),
            storageKey ?? $"publish-prepared/{Guid.NewGuid():N}",
            PublishingTestData.Sha256(PublishingTestData.ImageBytes(imageId is null ? 4 : 5)),
            "image/jpeg",
            64,
            1080,
            1350,
            Guid.NewGuid(),
            s_now);
}
