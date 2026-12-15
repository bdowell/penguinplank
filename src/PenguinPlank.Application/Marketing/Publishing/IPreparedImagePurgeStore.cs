using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The persistence boundary for prepared-image purging. The store re-reads every reference inside its own
/// transaction and re-runs <see cref="PreparedImagePurgePolicy"/>, so a reference created after an earlier check
/// still protects the image (Requirement 28.7).
/// </summary>
public interface IPreparedImagePurgeStore
{
    /// <summary>Lists unpurged image ids, oldest first, as candidates. The policy decides; a listed image may be retained.</summary>
    /// <param name="limit">The most ids to return; positive.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The candidate ids.</returns>
    Task<IReadOnlyList<Guid>> ListCandidatesAsync(int limit, CancellationToken cancellationToken);

    /// <summary>Loads the image facts and every reference to it, as the policy needs them.</summary>
    /// <param name="imageId">The image.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The input, or <see langword="null"/> when the image does not exist.</returns>
    Task<PurgeInput?> LoadPurgeInputAsync(Guid imageId, CancellationToken cancellationToken);

    /// <summary>
    /// Purges an image: inside one transaction it re-reads the references, evaluates the policy, and only when the
    /// image is still purgeable runs <paramref name="deleteBytesAsync"/>, then sets the purged state (once). A failed byte
    /// delete rolls back and leaves the record unpurged. While the transaction runs, no new reference to the image can commit:
    /// a store must hold the lock that serialises new references (or re-check the references after the callback and refuse),
    /// so an approval or delivery link that starts during the callback waits and then finds the image purged.
    /// </summary>
    /// <remarks>
    /// An exception thrown by <paramref name="deleteBytesAsync"/> is not mapped to <see cref="PurgeOutcome.DeleteFailed"/>:
    /// the transaction rolls back (the record stays unpurged) and the exception propagates, so the caller logs it as an
    /// unexpected failure. An expected failure is returned as a failed <see cref="Result"/> instead. If the bytes were
    /// already deleted before the exception, <see cref="MarkPurgedAsync"/> recovers the record. A SQL implementation keeps
    /// locks for the duration of the callback, so the delegate must do nothing slower than one file delete.
    /// </remarks>
    /// <param name="request">The purge request.</param>
    /// <param name="deleteBytesAsync">Deletes the stored bytes (normally <see cref="IPreparedImageStore.DeleteContentAsync"/>). Not called when the image is retained.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The result.</returns>
    Task<PurgeResult> TryPurgeAsync(PurgeRequest request, Func<CancellationToken, Task<Result>> deleteBytesAsync, CancellationToken cancellationToken);

    /// <summary>
    /// Marks an image purged without deleting bytes, for recovery when the bytes are already gone (for example after a
    /// crash between the delete and the mark). The policy is re-evaluated in the same transaction and the purged state is
    /// set only when it still holds, and only once.
    /// </summary>
    /// <param name="request">The purge request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The result; <see cref="PurgeOutcome.Retained"/> when a reference protects the image or it is already purged.</returns>
    Task<PurgeResult> MarkPurgedAsync(PurgeRequest request, CancellationToken cancellationToken);
}
