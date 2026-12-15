namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The persistence boundary for publishing evidence. The evidence row is created by
/// <see cref="IPublishingApprovalStore.ApproveAsync"/> in the approval's transaction, so this store has no insert: it
/// reads the evidence and appends the publication facts once. Evidence is never deleted and its image facts never change.
/// </summary>
public interface IPublishEvidenceStore
{
    /// <summary>Reads the evidence of an approval.</summary>
    /// <param name="approvalId">The approval id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The evidence, or <see langword="null"/>.</returns>
    Task<PublishEvidenceRecord?> GetAsync(Guid approvalId, CancellationToken cancellationToken);

    /// <summary>
    /// Appends the publication id and time. Each is write-once: repeating the same values succeeds, different values
    /// are a <see cref="StoreWriteStatus.Conflict"/>. The image facts are never modified.
    /// </summary>
    /// <param name="approvalId">The approval id.</param>
    /// <param name="remotePublicationId">The platform's publication id; not blank.</param>
    /// <param name="publishedAtUtc">When the post was published.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The write result.</returns>
    Task<StoreWriteResult> RecordPublicationAsync(Guid approvalId, string remotePublicationId, DateTimeOffset publishedAtUtc, CancellationToken cancellationToken);
}
