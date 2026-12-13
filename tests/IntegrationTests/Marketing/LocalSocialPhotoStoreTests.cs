using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using PenguinPlank.Application.Media;
using PenguinPlank.Application.Media.UseCases;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Media;
using PenguinPlank.Infrastructure.Marketing;
using PenguinPlank.Infrastructure.Media;

namespace IntegrationTests.Marketing;

/// <summary>The private social photo store against a real temporary folder.</summary>
public sealed class LocalSocialPhotoStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"pp-social-photos-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("image/jpeg", "jpeg")]
    [InlineData("image/png", "png")]
    [InlineData("image/webp", "webp")]
    public async Task SaveAsync_ValidImage_StoresItUnderARandomKeyAsync(string contentType, string kind)
    {
        byte[] bytes = ImageBytes(kind, 600);
        LocalSocialPhotoStore store = NewStore();

        Result<StoredMedia> result = await store.SaveAsync(Upload(contentType, bytes, "my-vacation-photo.jpg"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        StoredMedia stored = result.Value;
        Assert.Equal(32, stored.StorageKey.Value.Length);
        Assert.All(stored.StorageKey.Value, character => Assert.True(char.IsAsciiHexDigit(character)));
        Assert.DoesNotContain("vacation", stored.StorageKey.Value, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(contentType, stored.ContentType);
        Assert.Equal(bytes.Length, stored.SizeBytes);
        Assert.Equal(MediaCategory.Image, stored.Category);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), stored.Checksum);
        string path = Path.Combine(_root, LocalSocialPhotoStore.FolderName, stored.StorageKey.Value);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Single(Directory.EnumerateFileSystemEntries(Path.Combine(_root, LocalSocialPhotoStore.FolderName)));
    }

    [Fact]
    public async Task SaveAsync_SameFileTwice_UsesDifferentKeysAsync()
    {
        LocalSocialPhotoStore store = NewStore();
        byte[] bytes = ImageBytes("jpeg", 100);

        StoredMedia first = (await store.SaveAsync(Upload("image/jpeg", bytes), CancellationToken.None)).Value;
        StoredMedia second = (await store.SaveAsync(Upload("image/jpeg", bytes), CancellationToken.None)).Value;

        Assert.NotEqual(first.StorageKey, second.StorageKey);
    }

    [Theory]
    [InlineData("image/gif", "gif")]
    [InlineData("video/mp4", "mp4")]
    [InlineData("image/jpeg", "exe")]
    [InlineData("image/jpeg", "html")]
    [InlineData("image/jpeg", "png")]
    [InlineData("image/jpeg", "text")]
    [InlineData("application/pdf", "jpeg")]
    [InlineData("image/svg+xml", "svg")]
    public async Task SaveAsync_DisallowedUpload_IsRejectedAndNothingIsStoredAsync(string contentType, string kind)
    {
        LocalSocialPhotoStore store = NewStore();

        Result<StoredMedia> result = await store.SaveAsync(Upload(contentType, ImageBytes(kind, 300)), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.UploadRejected, result.Error.Code);
        AssertNoFilesStored();
    }

    [Fact]
    public async Task SaveAsync_EmptyUpload_IsRejectedAsync()
    {
        Result<StoredMedia> result = await NewStore().SaveAsync(Upload("image/jpeg", []), CancellationToken.None);

        Assert.Equal(ErrorCode.UploadRejected, result.Error.Code);
        AssertNoFilesStored();
    }

    [Fact]
    public async Task SaveAsync_DeclaredSizeOverTheImageLimit_IsRejectedAsync()
    {
        LocalSocialPhotoStore store = NewStore(imageMaxBytes: 1024);

        Result<StoredMedia> result = await store.SaveAsync(Upload("image/jpeg", ImageBytes("jpeg", 2000)), CancellationToken.None);

        Assert.Equal(ErrorCode.UploadRejected, result.Error.Code);
        AssertNoFilesStored();
    }

    [Fact]
    public async Task SaveAsync_StreamLongerThanDeclared_IsRejectedAndLeavesNoFileAsync()
    {
        LocalSocialPhotoStore store = NewStore(imageMaxBytes: 1024);
        byte[] bytes = ImageBytes("jpeg", 200_000);
        var upload = new MediaUpload("image/jpeg", 100, new MemoryStream(bytes), "liar.jpg");

        Result<StoredMedia> result = await store.SaveAsync(upload, CancellationToken.None);

        Assert.Equal(ErrorCode.UploadRejected, result.Error.Code);
        AssertNoFilesStored();
    }

    [Fact]
    public async Task SaveAsync_FileExactlyAtTheImageLimit_IsStoredAsync()
    {
        LocalSocialPhotoStore store = NewStore(imageMaxBytes: 1024);

        Result<StoredMedia> result = await store.SaveAsync(Upload("image/png", ImageBytes("png", 1024)), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1024, result.Value.SizeBytes);
    }

    [Theory]
    [InlineData("jpeg", "image/jpeg")]
    [InlineData("png", "image/png")]
    [InlineData("webp", "image/webp")]
    public async Task OpenAsync_StoredPhoto_ReturnsBytesAndTheDetectedContentTypeAsync(string kind, string expectedType)
    {
        LocalSocialPhotoStore store = NewStore();
        byte[] bytes = ImageBytes(kind, 400);
        StoredMedia stored = (await store.SaveAsync(Upload(expectedType, bytes), CancellationToken.None)).Value;

        Result<MediaContent> opened = await store.OpenAsync(stored.StorageKey, CancellationToken.None);

        Assert.True(opened.IsSuccess);
        using MediaContent content = opened.Value;
        using var copy = new MemoryStream();
        await content.Stream.CopyToAsync(copy);
        Assert.Equal(bytes, copy.ToArray());
        Assert.Equal(expectedType, content.ContentType);
        Assert.Equal(bytes.Length, content.SizeBytes);
    }

    [Fact]
    public async Task OpenAsync_UnknownKey_ReturnsNotFoundAsync()
    {
        Result<MediaContent> result = await NewStore().OpenAsync(new StorageKey(Guid.NewGuid().ToString("N")), CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task DeleteAsync_StoredPhoto_RemovesTheFileAsync()
    {
        LocalSocialPhotoStore store = NewStore();
        StoredMedia stored = (await store.SaveAsync(Upload("image/jpeg", ImageBytes("jpeg", 100)), CancellationToken.None)).Value;

        Result deleted = await store.DeleteAsync(stored.StorageKey, CancellationToken.None);

        Assert.True(deleted.IsSuccess);
        Assert.False(File.Exists(Path.Combine(_root, LocalSocialPhotoStore.FolderName, stored.StorageKey.Value)));
    }

    [Fact]
    public async Task DeleteAsync_UnknownKey_SucceedsAsync()
    {
        Result result = await NewStore().DeleteAsync(new StorageKey(Guid.NewGuid().ToString("N")), CancellationToken.None);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("..\\escape")]
    [InlineData("..\\..\\windows\\win.ini")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\temp\\x")]
    [InlineData("short")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    [InlineData("0123456789abcdef0123456789abcdef.jpg")]
    public async Task OpenAndDeleteAsync_PathTraversalKey_AreRejectedAndTouchNothingAsync(string key)
    {
        Directory.CreateDirectory(_root);
        string outside = Path.Combine(_root, "escape");
        await File.WriteAllTextAsync(outside, "keep me");
        LocalSocialPhotoStore store = NewStore();

        Result<MediaContent> opened = await store.OpenAsync(new StorageKey(key), CancellationToken.None);
        Result deleted = await store.DeleteAsync(new StorageKey(key), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, opened.Error.Code);
        Assert.Equal(ErrorCode.Validation, deleted.Error.Code);
        Assert.Equal("keep me", await File.ReadAllTextAsync(outside));
    }

    [Fact]
    public async Task OpenAsync_CanceledToken_ThrowsAsync()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            NewStore().OpenAsync(new StorageKey(Guid.NewGuid().ToString("N")), cancellation.Token));
    }

    [Fact]
    public void Constructor_BlankRootPath_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new LocalSocialPhotoStore(Options.Create(new FileStoreOptions { RootPath = " " }), new GuidStorageKeyGenerator()));
    }

    [Fact]
    public async Task IntegrityCheck_SocialPhotos_AreNotReportedAsMediaLibraryOrphansAsync()
    {
        LocalSocialPhotoStore photos = NewStore();
        var mediaFiles = new LocalFileStore(Options.Create(new FileStoreOptions { RootPath = _root }), new GuidStorageKeyGenerator());
        StoredMedia libraryFile = (await mediaFiles.SaveAsync(Upload("image/jpeg", ImageBytes("jpeg", 100)), CancellationToken.None)).Value;
        StoredMedia socialPhoto = (await photos.SaveAsync(Upload("image/jpeg", ImageBytes("jpeg", 100)), CancellationToken.None)).Value;
        var useCase = new DetectMediaIntegrityIssuesUseCase(
            new FixedKeyReader([libraryFile.StorageKey.Value]),
            mediaFiles);

        var report = await useCase.ExecuteAsync(CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(_root, LocalSocialPhotoStore.FolderName, socialPhoto.StorageKey.Value)));
        Assert.DoesNotContain(socialPhoto.StorageKey.Value, report.OrphanFileKeys);
        Assert.True(report.IsClean);
    }

    private LocalSocialPhotoStore NewStore(long imageMaxBytes = MediaSizeLimits.DefaultImageMaxBytes) =>
        new(
            Options.Create(new FileStoreOptions { RootPath = _root, ImageMaxBytes = imageMaxBytes }),
            new GuidStorageKeyGenerator());

    private static MediaUpload Upload(string contentType, byte[] bytes, string? fileName = null) =>
        new(contentType, bytes.Length, new MemoryStream(bytes), fileName);

    private void AssertNoFilesStored()
    {
        string folder = Path.Combine(_root, LocalSocialPhotoStore.FolderName);
        Assert.True(!Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any());
    }

    private static byte[] ImageBytes(string kind, int length)
    {
        byte[] header = kind switch
        {
            "jpeg" => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01],
            "png" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D],
            "webp" => [.. "RIFF"u8, 0x24, 0x00, 0x00, 0x00, .. "WEBP"u8, .. "VP8 "u8],
            "gif" => [.. "GIF89a"u8, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00],
            "mp4" => [0x00, 0x00, 0x00, 0x18, .. "ftypmp42"u8, 0x00, 0x00, 0x00, 0x00],
            "exe" => [.. "MZ"u8, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00],
            "html" => Encoding.ASCII.GetBytes("<html><script>alert(1)</script></html>"),
            "svg" => Encoding.ASCII.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>"),
            _ => Encoding.ASCII.GetBytes("just some plain text, not an image at all"),
        };

        byte[] bytes = new byte[Math.Max(length, header.Length)];
        header.CopyTo(bytes, 0);
        return bytes;
    }

    private sealed class FixedKeyReader : IMediaStorageKeyReader
    {
        private readonly IReadOnlyList<string> _keys;

        public FixedKeyReader(IReadOnlyList<string> keys)
        {
            _keys = keys;
        }

        public Task<IReadOnlyList<string>> GetAllStorageKeysAsync(CancellationToken cancellationToken) =>
            Task.FromResult(_keys);
    }
}
