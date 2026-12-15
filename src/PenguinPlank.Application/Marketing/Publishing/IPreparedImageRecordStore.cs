using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// Writes the <c>PreparedImages</c> database record. The bytes belong to the file store (<see cref="IPreparedImageStore"/>,
/// task 2.5 / B4). Creation order: the file store writes the bytes first, then calls <see cref="AddAsync"/>. A crash between
/// the two leaves an orphan file with no record; the orphan sweep is proposed for task 4.9 [G2-D4] (the prepared-image
/// purge service; not implemented yet) and nothing reads such a file because no record names it.
/// </summary>
public interface IPreparedImageRecordStore
{
    /// <summary>Inserts the record of a stored prepared image. The row is immutable except for its write-once purge time.</summary>
    /// <param name="image">The record to insert.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The stored record, or a validation failure when the image id or storage key is already used.</returns>
    Task<Result<PreparedImageRecord>> AddAsync(NewPreparedImageRecord image, CancellationToken cancellationToken);
}
