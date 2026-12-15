using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The append-only publishing audit log. There is no update or delete. Entries arrive already redacted
/// (<see cref="PublishAuditEntry"/> runs the detail through <see cref="Domain.Marketing.Publishing.PublishingRedactor"/>).
/// </summary>
public interface IPublishAuditLog
{
    /// <summary>
    /// Appends an entry. An entry id that already exists is refused with <see cref="ErrorCode.Validation"/> and the
    /// stored entry is not changed.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a failure.</returns>
    Task<Result> AppendAsync(PublishAuditEntry entry, CancellationToken cancellationToken);

    /// <summary>Reads the entries of an approval in time order.</summary>
    /// <param name="approvalId">The approval id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The entries.</returns>
    Task<IReadOnlyList<PublishAuditEntry>> ListForApprovalAsync(Guid approvalId, CancellationToken cancellationToken);

    /// <summary>Reads the entries of a job in time order.</summary>
    /// <param name="jobId">The job id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The entries.</returns>
    Task<IReadOnlyList<PublishAuditEntry>> ListForJobAsync(Guid jobId, CancellationToken cancellationToken);
}
