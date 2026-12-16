using PenguinPlank.Application.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>
/// Gives a store contract test one consistent set of stores that share one database. The in-memory harness is used
/// now; the EF harness added with the SQL Server stores implements the same interface, so the same contract tests run
/// against both.
/// </summary>
public interface IPublishingStoreHarness
{
    /// <summary>Gets the approval store.</summary>
    IPublishingApprovalStore Approvals { get; }

    /// <summary>Gets the job store.</summary>
    IPublishJobStore Jobs { get; }

    /// <summary>Gets the prepared image store.</summary>
    IPreparedImageStore Images { get; }

    /// <summary>Gets the writer of the prepared-image database record (the bytes belong to <see cref="Images"/>).</summary>
    IPreparedImageRecordStore ImageRecords { get; }

    /// <summary>Gets the prepared image purge store.</summary>
    IPreparedImagePurgeStore Purge { get; }

    /// <summary>Gets the evidence store.</summary>
    IPublishEvidenceStore Evidence { get; }

    /// <summary>Gets the delivery link store.</summary>
    IDeliveryLinkStore Links { get; }

    /// <summary>Gets the audit log.</summary>
    IPublishAuditLog Audit { get; }

    /// <summary>Gets the Meta connection store.</summary>
    IMetaConnectionStore Connections { get; }

    /// <summary>Reads every audit entry, including entries that name no approval or job (which the log cannot list by parent).</summary>
    /// <returns>All entries.</returns>
    Task<IReadOnlyList<PublishAuditEntry>> ListAllAuditEntriesAsync();
}
