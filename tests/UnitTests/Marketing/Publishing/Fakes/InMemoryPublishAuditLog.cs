using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>An in-memory, append-only <see cref="IPublishAuditLog"/>. It offers no way to change or remove an entry.</summary>
internal sealed class InMemoryPublishAuditLog : IPublishAuditLog
{
    private readonly InMemoryPublishingDatabase _database;

    public InMemoryPublishAuditLog(InMemoryPublishingDatabase database)
    {
        _database = database;
    }

    /// <inheritdoc />
    public Task<Result> AppendAsync(PublishAuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return _database.TransactAsync(
            () =>
            {
                if (_database.Audit.Any(existing => existing.EntryId == entry.EntryId))
                {
                    return Result.Failure(ErrorCode.Validation, "The audit entry id already exists.");
                }

                _database.Faults.Step("audit.append");
                _database.Audit.Add(entry);
                return Result.Success();
            },
            result => result.IsSuccess,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PublishAuditEntry>> ListForApprovalAsync(Guid approvalId, CancellationToken cancellationToken) =>
        _database.ReadAsync<IReadOnlyList<PublishAuditEntry>>(
            () => [.. _database.Audit.Where(entry => entry.ApprovalId == approvalId).OrderBy(entry => entry.OccurredAtUtc)],
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<PublishAuditEntry>> ListForJobAsync(Guid jobId, CancellationToken cancellationToken) =>
        _database.ReadAsync<IReadOnlyList<PublishAuditEntry>>(
            () => [.. _database.Audit.Where(entry => entry.JobId == jobId).OrderBy(entry => entry.OccurredAtUtc)],
            cancellationToken);
}
