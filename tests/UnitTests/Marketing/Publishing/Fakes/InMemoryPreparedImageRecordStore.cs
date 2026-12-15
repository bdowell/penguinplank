using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>An in-memory <see cref="IPreparedImageRecordStore"/> over the shared fake database. It models the unique image id and storage key.</summary>
internal sealed class InMemoryPreparedImageRecordStore : IPreparedImageRecordStore
{
    private readonly InMemoryPublishingDatabase _database;

    public InMemoryPreparedImageRecordStore(InMemoryPublishingDatabase database)
    {
        _database = database;
    }

    /// <inheritdoc />
    public Task<Result<PreparedImageRecord>> AddAsync(NewPreparedImageRecord image, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        return _database.TransactAsync(
            () =>
            {
                if (_database.Images.ContainsKey(image.ImageId) || _database.StorageKeys.Contains(image.StorageKey))
                {
                    return Result.Failure<PreparedImageRecord>(ErrorCode.Validation, "The image id or storage key is already in use.");
                }

                var record = new PreparedImageRecord(
                    image.ImageId,
                    image.Sha256,
                    image.MimeType,
                    image.SizeBytes,
                    image.Width,
                    image.Height,
                    image.SourcePhotoId,
                    image.CreatedAtUtc,
                    null);
                _database.Faults.Step("image.insert");
                _database.Images[record.Id] = record;
                _database.StorageKeys.Add(image.StorageKey);
                return Result.Success(record);
            },
            result => result.IsSuccess,
            cancellationToken);
    }
}
