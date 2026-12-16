namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The persistence boundary for publishing evidence. The evidence row is created by
/// <see cref="IPublishingApprovalStore.ApproveAsync"/> in the approval's transaction, so this store has no insert: it
/// only reads the evidence. The publication facts (remote publication id and time) are written by
/// <see cref="IPublishJobStore.CompletePublicationAsync"/> in the same transaction as the job's move to Published. There
/// is deliberately no separate write here: a separate commit could leave evidence without the job, or the job Published
/// without evidence. Evidence is never deleted and its image facts never change.
/// </summary>
public interface IPublishEvidenceStore
{
    /// <summary>Reads the evidence of an approval.</summary>
    /// <param name="approvalId">The approval id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The evidence, or <see langword="null"/>.</returns>
    Task<PublishEvidenceRecord?> GetAsync(Guid approvalId, CancellationToken cancellationToken);
}
