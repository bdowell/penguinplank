using System.Globalization;
using System.Security.Cryptography;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>
/// An in-memory <see cref="IPreparedImageStore"/>. The record lives in the database and the bytes in a separate map, as a
/// database row and a file do. It never exposes a storage key.
/// </summary>
internal sealed class InMemoryPreparedImageStore : IPreparedImageStore
{
    private readonly InMemoryPublishingDatabase _database;

    public InMemoryPreparedImageStore(InMemoryPublishingDatabase database)
    {
        _database = database;
    }

    /// <inheritdoc />
    public async Task<Result<PreparedImageRecord>> SaveAsync(PreparedImageSaveRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.Equals(request.MimeType, PublishEvidence.JpegMimeType, StringComparison.OrdinalIgnoreCase)
            || request.ImageId == Guid.Empty
            || request.Width <= 0
            || request.Height <= 0)
        {
            return Result.Failure<PreparedImageRecord>(ErrorCode.Validation, "The image type or size is not allowed.");
        }

        using var buffer = new MemoryStream();
        await request.Content.CopyToAsync(buffer, cancellationToken);
        byte[] bytes = buffer.ToArray();
        if (bytes.Length == 0)
        {
            return Result.Failure<PreparedImageRecord>(ErrorCode.Validation, "The image is empty.");
        }

        string actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLower(CultureInfo.InvariantCulture);
        if (!string.Equals(actual, request.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure<PreparedImageRecord>(ErrorCode.Validation, "The image does not match the confirmed checksum.");
        }

        return await _database.TransactAsync(
            () =>
            {
                if (_database.Images.ContainsKey(request.ImageId))
                {
                    return Result.Failure<PreparedImageRecord>(ErrorCode.Validation, "The image id is already in use.");
                }

                var record = new PreparedImageRecord(
                    request.ImageId,
                    actual,
                    PublishEvidence.JpegMimeType,
                    bytes.Length,
                    request.Width,
                    request.Height,
                    request.SourcePhotoId,
                    request.CreatedAtUtc,
                    null);
                _database.Faults.Step("image.insert");
                _database.Images[record.Id] = record;
                _database.Bytes[record.Id] = bytes;
                return Result.Success(record);
            },
            result => result.IsSuccess,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<PreparedImageRecord?> GetAsync(Guid imageId, CancellationToken cancellationToken) =>
        _database.ReadAsync(() => _database.Images.GetValueOrDefault(imageId), cancellationToken);

    /// <inheritdoc />
    public Task<Result<PreparedImageHandle>> OpenReadAsync(Guid imageId, CancellationToken cancellationToken) =>
        _database.ReadAsync(
            () =>
            {
                if (!_database.Images.TryGetValue(imageId, out PreparedImageRecord? record) || record.IsPurged
                    || !_database.Bytes.TryGetValue(imageId, out byte[]? bytes))
                {
                    return Result.Failure<PreparedImageHandle>(ErrorCode.NotFound, "The prepared image is not available.");
                }

                return Result.Success(new PreparedImageHandle(new MemoryStream(bytes, writable: false), bytes.Length, record.Sha256));
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<Result<string>> ComputeSha256Async(Guid imageId, CancellationToken cancellationToken) =>
        _database.ReadAsync(
            () =>
            {
                if (!_database.Images.TryGetValue(imageId, out PreparedImageRecord? record) || record.IsPurged
                    || !_database.Bytes.TryGetValue(imageId, out byte[]? bytes))
                {
                    return Result.Failure<string>(ErrorCode.NotFound, "The prepared image is not available.");
                }

                return Result.Success(Convert.ToHexString(SHA256.HashData(bytes)).ToLower(CultureInfo.InvariantCulture));
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<Result> DeleteContentAsync(Guid imageId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _database.Faults.Step("image.deleteBytes");
        _database.Bytes.TryRemove(imageId, out _);
        return Task.FromResult(Result.Success());
    }
}
