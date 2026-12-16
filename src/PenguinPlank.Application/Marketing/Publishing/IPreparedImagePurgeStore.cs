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
    /// <summary>
    /// Lists one page of unpurged image ids, ordered by creation time and then id, as candidates. The policy decides; a listed
    /// image may be retained. A retained image stays unpurged and is listed again, so a caller that always asks for the first
    /// page sees the same oldest images forever. The caller therefore pages: it passes the last id of the previous page as
    /// <paramref name="afterImageId"/>, and a page shorter than <paramref name="limit"/> ends the scan (start again from
    /// <see langword="null"/> on the next cycle).
    /// </summary>
    /// <param name="limit">The most ids to return; positive.</param>
    /// <param name="afterImageId">The last id of the previous page, or <see langword="null"/> for the first page. An unknown id yields an empty page.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The candidate ids after the cursor.</returns>
    Task<IReadOnlyList<Guid>> ListCandidatesAsync(int limit, Guid? afterImageId, CancellationToken cancellationToken);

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
    /// already deleted before the exception, <see cref="MarkPurgedAsync"/> with <see cref="PurgeMarkMode.BytesConfirmedMissing"/>
    /// recovers the record. The callback holds the image row lock, so it must be bounded (a deadline shorter than the
    /// command timeout), honour the cancellation token and do no network I/O. A SQL implementation keeps
    /// locks for the duration of the callback, so the delegate must do nothing slower than one file delete.
    /// </remarks>
    /// <param name="request">The purge request.</param>
    /// <param name="deleteBytesAsync">Deletes the stored bytes (normally <see cref="IPreparedImageStore.DeleteContentAsync"/>). Not called when the image is retained.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The result.</returns>
    Task<PurgeResult> TryPurgeAsync(PurgeRequest request, Func<CancellationToken, Task<Result>> deleteBytesAsync, CancellationToken cancellationToken);

    /// <summary>
    /// Marks an image purged without deleting bytes, for recovery when the bytes are already gone (for example after a
    /// crash, or a failed commit, between the delete and the mark). The purged state is set only once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="PurgeMarkMode.PolicyChecked"/>: the policy is re-evaluated in the same transaction and the purged state is
    /// set only when it still holds.
    /// </para>
    /// <para>
    /// <see cref="PurgeMarkMode.BytesConfirmedMissing"/>: the purge-recovery caller has confirmed the bytes are gone (a
    /// record whose bytes are missing is the state left by a byte delete whose commit failed). The store marks the record
    /// purged regardless of references created after that failed commit and appends one system audit entry
    /// (<see cref="PurgeRequest.ToBytesMissingAuditEntry"/>) in the same transaction. This is authoritative on purpose: the
    /// bytes cannot come back, so retaining the record protects nothing, and leaving it unpurged would let
    /// <c>ApproveAsync</c> and delivery-link creation attach new references to an image that cannot be read. After the mark,
    /// both refuse the image. A job created in the window is not changed by the store; the publisher stops it before any
    /// publish call because the stored bytes cannot be read (Requirement 15.1, hold <c>ImageChecksumMismatch</c>).
    /// </para>
    /// <para>
    /// The store cannot see the file store, so it does not verify that the bytes are missing; only the purge-recovery
    /// caller (B4) may use this mode, and only after the file store reported the content absent.
    /// </para>
    /// </remarks>
    /// <param name="request">The purge request. <see cref="PurgeRequest.AuditEntryId"/> is required for <see cref="PurgeMarkMode.BytesConfirmedMissing"/>.</param>
    /// <param name="mode">How the store decides whether to mark the image.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The result. <see cref="PurgeOutcome.Retained"/> when an already purged image (both modes; no audit entry is written)
    /// or, in <see cref="PurgeMarkMode.PolicyChecked"/> mode only, a reference protects the image.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="mode"/> is <see cref="PurgeMarkMode.BytesConfirmedMissing"/> and the request has no audit entry id.</exception>
    Task<PurgeResult> MarkPurgedAsync(PurgeRequest request, PurgeMarkMode mode, CancellationToken cancellationToken);
}
