using PenguinPlank.Application.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>
/// An in-memory <see cref="IPublishEvidenceStore"/>. The evidence is created by the approval store and its publication
/// facts are written by <see cref="InMemoryPublishJobStore.CompletePublicationAsync"/>; this store only reads.
/// </summary>
internal sealed class InMemoryPublishEvidenceStore : IPublishEvidenceStore
{
    private readonly InMemoryPublishingDatabase _database;

    public InMemoryPublishEvidenceStore(InMemoryPublishingDatabase database)
    {
        _database = database;
    }

    /// <inheritdoc />
    public Task<PublishEvidenceRecord?> GetAsync(Guid approvalId, CancellationToken cancellationToken) =>
        _database.ReadAsync(() => _database.Evidence.GetValueOrDefault(approvalId), cancellationToken);
}
