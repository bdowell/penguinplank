namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>How <see cref="IPreparedImagePurgeStore.MarkPurgedAsync"/> decides whether to mark an image purged.</summary>
public enum PurgeMarkMode
{
    /// <summary>
    /// The store re-evaluates <see cref="PenguinPlank.Domain.Marketing.Publishing.PreparedImagePurgePolicy"/> and marks the
    /// image purged only when it is still purgeable; a reference that protects it gives <see cref="PurgeOutcome.Retained"/>.
    /// </summary>
    PolicyChecked = 0,

    /// <summary>
    /// The caller has confirmed that the image bytes no longer exist (the purge-recovery path after a byte delete whose
    /// commit failed). The store marks the record purged regardless of references created after the failed commit, because
    /// retaining an image that has no bytes protects nothing, and it appends one audit entry in the same transaction.
    /// Only the purge-recovery caller may use this mode. <see cref="PurgeRequest.AuditEntryId"/> is required.
    /// </summary>
    BytesConfirmedMissing = 1,
}
