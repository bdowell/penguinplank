using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>
/// The SQL Server implementation of <see cref="IPreparedImageRecordStore"/>: a single insert into <c>PreparedImages</c>. The file
/// store writes the bytes FIRST and calls this second, so a crash between the two leaves an orphan file with no record (never
/// a record without bytes). A duplicate image id or storage key is a validation failure, not an exception.
/// </summary>
public sealed class EfPreparedImageRecordStore : IPreparedImageRecordStore
{
    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;

    /// <summary>Initializes the store.</summary>
    /// <param name="factory">Creates one context per operation.</param>
    public EfPreparedImageRecordStore(IDbContextFactory<PenguinPlankDbContext> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    /// <inheritdoc />
    public async Task<Result<PreparedImageRecord>> AddAsync(NewPreparedImageRecord image, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = new StoredPreparedImage
        {
            Id = image.ImageId,
            CreatedAtUtc = image.CreatedAtUtc,
            UpdatedAtUtc = image.CreatedAtUtc,
            StorageKey = image.StorageKey,
            MimeType = image.MimeType,
            SizeBytes = image.SizeBytes,
            Width = image.Width,
            Height = image.Height,
            Sha256 = image.Sha256,
            SourcePhotoId = image.SourcePhotoId,
        };
        db.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (PublishingStoreSupport.IsUniqueViolation(exception))
        {
            return Result.Failure<PreparedImageRecord>(ErrorCode.Validation, "The image id or storage key is already in use.");
        }

        return Result.Success(PublishingRowMapper.ToRecord(row));
    }
}
