using PenguinPlank.Application.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Fakes;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>The in-memory <see cref="IPublishingStoreHarness"/>: every store shares one <see cref="InMemoryPublishingDatabase"/>.</summary>
public sealed class InMemoryPublishingStoreHarness : IPublishingStoreHarness
{
    private readonly InMemoryPublishingDatabase _database = new();

    /// <summary>Initializes a new instance of the <see cref="InMemoryPublishingStoreHarness"/> class.</summary>
    public InMemoryPublishingStoreHarness()
    {
        Approvals = new InMemoryPublishingApprovalStore(_database);
        Jobs = new InMemoryPublishJobStore(_database);
        Images = new InMemoryPreparedImageStore(_database);
        ImageRecords = new InMemoryPreparedImageRecordStore(_database);
        Purge = new InMemoryPreparedImagePurgeStore(_database);
        Evidence = new InMemoryPublishEvidenceStore(_database);
        Links = new InMemoryDeliveryLinkStore(_database);
        Audit = new InMemoryPublishAuditLog(_database);
        Connections = new InMemoryMetaConnectionStore(_database);
    }

    /// <inheritdoc />
    public IPublishingApprovalStore Approvals { get; }

    /// <inheritdoc />
    public IPublishJobStore Jobs { get; }

    /// <inheritdoc />
    public IPreparedImageStore Images { get; }

    public IPreparedImageRecordStore ImageRecords { get; }

    /// <inheritdoc />
    public IPreparedImagePurgeStore Purge { get; }

    /// <inheritdoc />
    public IPublishEvidenceStore Evidence { get; }

    /// <inheritdoc />
    public IDeliveryLinkStore Links { get; }

    /// <inheritdoc />
    public IPublishAuditLog Audit { get; }

    /// <inheritdoc />
    public IMetaConnectionStore Connections { get; }

    /// <inheritdoc />
    public Task<IReadOnlyList<PublishAuditEntry>> ListAllAuditEntriesAsync() =>
        Task.FromResult<IReadOnlyList<PublishAuditEntry>>([.. _database.Audit]);

    /// <summary>Gets the failure injector the stores consult before each write step.</summary>
    public WriteFaultInjector Faults => _database.Faults;

    /// <summary>Gets the shared database, for tests of the rules a SQL trigger enforces on raw statements.</summary>
    internal InMemoryPublishingDatabase Database => _database;
}
