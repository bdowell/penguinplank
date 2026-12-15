using PenguinPlank.Application.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>An in-memory <see cref="IPublishEvidenceStore"/>. Image facts never change; publication facts are write-once.</summary>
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

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordPublicationAsync(Guid approvalId, string remotePublicationId, DateTimeOffset publishedAtUtc, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePublicationId);
        return _database.TransactAsync(
            () =>
            {
                if (!_database.Evidence.TryGetValue(approvalId, out PublishEvidenceRecord? evidence))
                {
                    return StoreWriteResult.NotFound("The evidence does not exist.");
                }

                if (evidence.IsComplete)
                {
                    bool same = string.Equals(evidence.RemotePublicationId, remotePublicationId, StringComparison.Ordinal)
                        && evidence.PublishedAtUtc == publishedAtUtc;
                    return same ? StoreWriteResult.Ok() : StoreWriteResult.Conflict("The publication facts are already recorded.");
                }

                _database.Faults.Step("evidence.publication");
                _database.Evidence[approvalId] = evidence with { RemotePublicationId = remotePublicationId, PublishedAtUtc = publishedAtUtc };
                return StoreWriteResult.Ok();
            },
            result => result.IsOk,
            cancellationToken);
    }
}
