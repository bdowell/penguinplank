using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using PenguinPlank.Application.Media;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
namespace PenguinPlank.Infrastructure.Media;

/// <summary>
/// Stores production attachment files in the <c>attachments</c> folder under the configured file store root, which is
/// outside the web root. Keys are random; a file name from the client never reaches the file system. The folder is kept
/// apart from media files, so the media integrity check never sees attachment files as orphans.
/// </summary>
public sealed class LocalAttachmentFileStore : IAttachmentFileStore
{
    /// <summary>The folder under the file store root.</summary>
    public const string FolderName = "attachments";

    private readonly string _root;
    private readonly IStorageKeyGenerator _keys;

    /// <summary>Creates the store.</summary>
    /// <param name="options">The file store options; their root path must be outside the web root.</param>
    /// <param name="keys">Creates random keys.</param>
    public LocalAttachmentFileStore(IOptions<FileStoreOptions> options, IStorageKeyGenerator keys)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(keys);
        if (string.IsNullOrWhiteSpace(options.Value.RootPath))
        {
            throw new InvalidOperationException("FileStore:RootPath must be configured with a directory outside the web root.");
        }

        _root = Path.Combine(Path.GetFullPath(options.Value.RootPath), FolderName);
        _keys = keys;
    }

    /// <inheritdoc />
    public async Task<Result<StoredAttachmentFile>> SaveAsync(Stream content, long maximumBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        string key = _keys.NewKey().Value;
        Directory.CreateDirectory(_root);
        string path = PathFor(key);
        long total = 0;
        try
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > maximumBytes)
                    {
                        break;
                    }

                    hasher.AppendData(buffer, 0, read);
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }

            if (total > maximumBytes || total == 0)
            {
                TryDelete(path);
                return total == 0
                    ? Result.Failure<StoredAttachmentFile>(ErrorCode.Validation, "The file is empty.")
                    : Result.Failure<StoredAttachmentFile>(ErrorCode.UploadRejected, PenguinPlank.Domain.Production.AttachmentFilePolicy.TooLargeMessage(maximumBytes));
            }

            return Result.Success(new StoredAttachmentFile(key, total, Convert.ToHexStringLower(hasher.GetHashAndReset())));
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    /// <inheritdoc />
    public Task<Stream?> OpenAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = PathFor(storageKey);
        return Task.FromResult<Stream?>(File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true)
            : null);
    }

    /// <inheritdoc />
    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        TryDelete(PathFor(storageKey));
        return Task.CompletedTask;
    }

    // Keys are 32 hex characters; anything else could name a path outside the folder and is refused.
    private string PathFor(string key)
    {
        if (key.Length != 32 || !key.All(char.IsAsciiHexDigit))
        {
            throw new InvalidOperationException("The attachment storage key is not valid.");
        }

        return Path.Combine(_root, key);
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
        }
    }
}
