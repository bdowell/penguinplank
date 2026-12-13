using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Application.Media;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Media;

namespace PenguinPlank.Infrastructure.Marketing;

/// <summary>
/// Stores uploaded social draft photos on local disk in their own <c>social-photos</c> folder under
/// <c>FileStore:RootPath</c>, under random keys. Photos are not <c>MediaAsset</c> rows and are never listed in the
/// media library.
/// </summary>
/// <remarks>
/// <para>
/// <c>LocalFileStore</c> lists only the files directly under the root, so the media integrity check never sees files in
/// this subfolder and cannot report them as orphans. The attachment store relies on the same arrangement.
/// </para>
/// <para>
/// Only JPEG, PNG and WebP are accepted. The existing upload policy rejects executables, HTML and mismatched
/// signatures first, then this store refuses GIF and video, which the shared policy would allow for the media library.
/// </para>
/// </remarks>
public sealed class LocalSocialPhotoStore : ISocialPhotoStore
{
    /// <summary>The folder under the file store root that holds the photos.</summary>
    public const string FolderName = "social-photos";

    private const int KeyLength = 32;
    private const int BufferSize = 81920;
    private const string UnknownContentType = "application/octet-stream";
    private const string NotAllowedMessage = "Only JPEG, PNG and WebP photos can be added to a draft.";

    private static readonly string[] s_allowedTypes = ["image/jpeg", "image/png", "image/webp"];

    private readonly string _root;
    private readonly MediaSizeLimits _limits;
    private readonly IStorageKeyGenerator _keys;

    /// <summary>Initializes the store.</summary>
    /// <param name="options">The file store options (root path and image size limit).</param>
    /// <param name="keys">Creates the random storage keys.</param>
    public LocalSocialPhotoStore(IOptions<FileStoreOptions> options, IStorageKeyGenerator keys)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(keys);
        if (string.IsNullOrWhiteSpace(options.Value.RootPath))
        {
            throw new InvalidOperationException("FileStore:RootPath must be configured with a directory outside the web root.");
        }

        _root = Path.Combine(Path.GetFullPath(options.Value.RootPath), FolderName);
        _limits = options.Value.SizeLimits();
        _keys = keys;
    }

    /// <inheritdoc />
    public async Task<Result<StoredMedia>> SaveAsync(MediaUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);

        byte[] probe = new byte[MediaUploadValidationPolicy.SignatureProbeLength];
        int probeLength = await ReadLeadingBytesAsync(upload.Content, probe, cancellationToken).ConfigureAwait(false);
        MediaUploadValidationResult validation = MediaUploadValidationPolicy.Validate(
            upload.ClaimedContentType,
            upload.DeclaredSizeBytes,
            probe.AsSpan(0, probeLength),
            _limits);
        if (validation.IsRejected)
        {
            return Result.Failure<StoredMedia>(ErrorCode.UploadRejected, validation.Message);
        }

        string contentType = upload.ClaimedContentType.Trim().ToLowerInvariant();
        if (validation.Category != MediaCategory.Image || !s_allowedTypes.Contains(contentType, StringComparer.Ordinal))
        {
            return Result.Failure<StoredMedia>(ErrorCode.UploadRejected, NotAllowedMessage);
        }

        string key = _keys.NewKey().Value;
        string path = PathFor(key);
        Directory.CreateDirectory(_root);

        try
        {
            (long total, string checksum) = await WriteAsync(upload.Content, probe, probeLength, path, cancellationToken)
                .ConfigureAwait(false);
            if (total > _limits.ImageMaxBytes)
            {
                TryDelete(path);
                return Result.Failure<StoredMedia>(
                    ErrorCode.UploadRejected,
                    "The upload exceeds the maximum allowed size for its media type.");
            }

            return Result.Success(new StoredMedia(new StorageKey(key), contentType, total, MediaCategory.Image, checksum));
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<Result<MediaContent>> OpenAsync(StorageKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryResolvePath(key.Value, out string path))
        {
            return Result.Failure<MediaContent>(ErrorCode.Validation, "The photo key is not valid.");
        }

        if (!File.Exists(path))
        {
            return Result.Failure<MediaContent>(ErrorCode.NotFound, "The photo file was not found.");
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        try
        {
            byte[] head = new byte[MediaUploadValidationPolicy.SignatureProbeLength];
            int headLength = await ReadLeadingBytesAsync(stream, head, cancellationToken).ConfigureAwait(false);
            stream.Position = 0;
            return Result.Success(new MediaContent(stream, SniffContentType(head.AsSpan(0, headLength)), stream.Length));
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public Task<Result> DeleteAsync(StorageKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryResolvePath(key.Value, out string path))
        {
            return Task.FromResult(Result.Failure(ErrorCode.Validation, "The photo key is not valid."));
        }

        TryDelete(path);
        return Task.FromResult(Result.Success());
    }

    private static async Task<int> ReadLeadingBytesAsync(Stream content, byte[] buffer, CancellationToken cancellationToken)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await content.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    // The stored type comes from the bytes, not from a client claim, so the response header is always accurate.
    private static string SniffContentType(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (head.Length >= 8 && head[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "image/png";
        }

        if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        return UnknownContentType;
    }

    private async Task<(long Total, string Checksum)> WriteAsync(
        Stream content,
        byte[] probe,
        int probeLength,
        string path,
        CancellationToken cancellationToken)
    {
        long maximum = _limits.ImageMaxBytes;
        long total = probeLength;
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);

        hasher.AppendData(probe, 0, probeLength);
        await destination.WriteAsync(probe.AsMemory(0, probeLength), cancellationToken).ConfigureAwait(false);

        byte[] buffer = new byte[BufferSize];
        int read;
        while (total <= maximum && (read = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maximum)
            {
                break;
            }

            hasher.AppendData(buffer, 0, read);
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return (total, Convert.ToHexStringLower(hasher.GetHashAndReset()));
    }

    private string PathFor(string key)
    {
        if (!TryResolvePath(key, out string path))
        {
            throw new InvalidOperationException("The generated photo key is not valid.");
        }

        return path;
    }

    // Keys are 32 hex characters. Anything else could name a path outside the folder and is refused.
    private bool TryResolvePath(string key, out string path)
    {
        path = string.Empty;
        if (key.Length != KeyLength || !key.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        string candidate = Path.GetFullPath(Path.Combine(_root, key));
        string rootWithSeparator = _root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(rootWithSeparator, StringComparison.Ordinal))
        {
            return false;
        }

        path = candidate;
        return true;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort: a failed cleanup must not hide the original outcome.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort, as above.
        }
    }
}
