using System.Collections.Concurrent;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>A stored delivery link row. Holds the token hash only.</summary>
internal sealed record StoredDeliveryLink(
    Guid LinkId,
    Guid PreparedImageId,
    Guid ApprovalId,
    DeliveryTokenHash TokenHash,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc,
    int ServeCount);

/// <summary>A stored connection row. Holds ciphertext, which only the ciphertext read method exposes.</summary>
internal sealed record StoredMetaConnection(
    NewMetaConnection Source,
    bool IsCurrent,
    DateTimeOffset? TokenInvalidatedAtUtc,
    OwnerConfirmations Confirmations,
    ConnectionState FacebookState,
    ConnectionState InstagramState,
    bool HasUserToken,
    bool HasPageToken,
    StoreVersion Version);

/// <summary>
/// The shared state behind the in-memory publishing stores, standing in for one relational database. Every composite
/// operation runs in a transaction: the work runs against the live tables and any exception, or a result the caller
/// rejects, restores the tables to their state before the operation. One gate serialises transactions, so claim and
/// fencing checks are atomic. The database also models the rules a SQL Server trigger enforces for raw statements.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The SemaphoreSlim never exposes AvailableWaitHandle, so it holds no unmanaged resource and a disposable test fake would only add noise.")]
internal sealed class InMemoryPublishingDatabase
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _versionCounter;

    /// <summary>Gets the failure injector the stores consult before each write step.</summary>
    public WriteFaultInjector Faults { get; } = new();

    /// <summary>Gets the stored prepared-image bytes. They live outside the transaction, like files outside a database.</summary>
    public ConcurrentDictionary<Guid, byte[]> Bytes { get; } = new();

    /// <summary>Gets the storage keys of the image records added through <see cref="IPreparedImageRecordStore"/> (written after the failure step, so never rolled back).</summary>
    public HashSet<string> StorageKeys { get; } = [];

    public Dictionary<Guid, ApprovalRecord> Approvals { get; private set; } = [];

    public Dictionary<Guid, PublishJobRecord> Jobs { get; private set; } = [];

    public Dictionary<Guid, PublishAttemptRecord> Attempts { get; private set; } = [];

    public Dictionary<Guid, PreparedImageRecord> Images { get; private set; } = [];

    public Dictionary<Guid, PublishEvidenceRecord> Evidence { get; private set; } = [];

    public Dictionary<Guid, StoredDeliveryLink> Links { get; private set; } = [];

    public List<PublishAuditEntry> Audit { get; private set; } = [];

    public Dictionary<Guid, StoredMetaConnection> Connections { get; private set; } = [];

    /// <summary>Returns a new, never-reused version value.</summary>
    /// <returns>The version.</returns>
    public StoreVersion NextVersion() => new((ulong)Interlocked.Increment(ref _versionCounter));

    /// <summary>Runs a read under the gate.</summary>
    /// <typeparam name="TResult">The result type.</typeparam>
    /// <param name="read">The read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The result.</returns>
    public async Task<TResult> ReadAsync<TResult>(Func<TResult> read, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return read();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Runs a write transaction. The tables are restored on an exception or when <paramref name="commitIf"/> returns false.</summary>
    /// <typeparam name="TResult">The result type.</typeparam>
    /// <param name="work">The work.</param>
    /// <param name="commitIf">Whether the result means the work should be kept.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The result.</returns>
    public Task<TResult> TransactAsync<TResult>(Func<TResult> work, Func<TResult, bool> commitIf, CancellationToken cancellationToken) =>
        TransactAsync(() => Task.FromResult(work()), commitIf, cancellationToken);

    /// <summary>Runs an asynchronous write transaction. The tables are restored on an exception or when <paramref name="commitIf"/> returns false.</summary>
    /// <typeparam name="TResult">The result type.</typeparam>
    /// <param name="work">The work.</param>
    /// <param name="commitIf">Whether the result means the work should be kept.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The result.</returns>
    public async Task<TResult> TransactAsync<TResult>(Func<Task<TResult>> work, Func<TResult, bool> commitIf, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Snapshot snapshot = TakeSnapshot();
            TResult result;
            try
            {
                result = await work();
            }
            catch
            {
                Restore(snapshot);
                throw;
            }

            if (!commitIf(result))
            {
                Restore(snapshot);
            }

            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Returns the id of the job of an approval, or null. Call under the gate.</summary>
    /// <param name="approvalId">The approval.</param>
    /// <returns>The job id.</returns>
    public Guid? JobIdForApproval(Guid approvalId) =>
        Jobs.Values.FirstOrDefault(job => job.ApprovalId == approvalId)?.JobId;

    /// <summary>Returns an approval with its job id filled in, as a join would. Call under the gate.</summary>
    /// <param name="approval">The stored approval.</param>
    /// <returns>The read model.</returns>
    public ApprovalRecord WithJob(ApprovalRecord approval) => approval with { JobId = JobIdForApproval(approval.ApprovalId) };

    /// <summary>Models <c>DELETE</c> of a job. The database refuses it while an Approved approval needs the job.</summary>
    /// <param name="jobId">The job.</param>
    /// <returns><see langword="true"/> when the delete was allowed and applied.</returns>
    public bool TryDeleteJob(Guid jobId)
    {
        _gate.Wait();
        try
        {
            if (!Jobs.TryGetValue(jobId, out PublishJobRecord? job))
            {
                return false;
            }

            bool required = Approvals.TryGetValue(job.ApprovalId, out ApprovalRecord? approval) && approval.State == ApprovalState.Approved;
            if (required)
            {
                return false;
            }

            Jobs.Remove(jobId);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Models <c>UPDATE PublishJobs SET ApprovalId = ...</c>. The column is immutable, so any change of approval is refused.</summary>
    /// <param name="jobId">The job.</param>
    /// <param name="newApprovalId">The approval to move the job to.</param>
    /// <returns><see langword="true"/> only for a no-op update that keeps the same approval.</returns>
    public bool TryReassignJob(Guid jobId, Guid newApprovalId)
    {
        _gate.Wait();
        try
        {
            return Jobs.TryGetValue(jobId, out PublishJobRecord? job) && job.ApprovalId == newApprovalId;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Models <c>DELETE</c> of an approval. The database refuses it for every existing approval.</summary>
    /// <param name="approvalId">The approval.</param>
    /// <returns><see langword="true"/> only when no such approval exists (nothing to delete).</returns>
    public bool TryDeleteApproval(Guid approvalId)
    {
        _gate.Wait();
        try
        {
            return !Approvals.ContainsKey(approvalId);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Models a raw <c>UPDATE ... SET State = ...</c>. Moving to Approved needs an existing job and evidence row.</summary>
    /// <param name="approvalId">The approval.</param>
    /// <param name="state">The new state.</param>
    /// <returns><see langword="true"/> when the update was allowed and applied.</returns>
    public bool TrySetApprovalState(Guid approvalId, ApprovalState state)
    {
        _gate.Wait();
        try
        {
            if (!Approvals.TryGetValue(approvalId, out ApprovalRecord? approval))
            {
                return false;
            }

            if (state == ApprovalState.Approved && (JobIdForApproval(approvalId) is null || !Evidence.ContainsKey(approvalId)))
            {
                return false;
            }

            Approvals[approvalId] = approval with { State = state };
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Models <c>DELETE</c> of an evidence row. The database refuses it for every existing row.</summary>
    /// <param name="approvalId">The approval.</param>
    /// <returns><see langword="true"/> only when no such evidence exists (nothing to delete).</returns>
    public bool TryDeleteEvidence(Guid approvalId)
    {
        _gate.Wait();
        try
        {
            return !Evidence.ContainsKey(approvalId);
        }
        finally
        {
            _gate.Release();
        }
    }
    private Snapshot TakeSnapshot() =>
        new(
            new Dictionary<Guid, ApprovalRecord>(Approvals),
            new Dictionary<Guid, PublishJobRecord>(Jobs),
            new Dictionary<Guid, PublishAttemptRecord>(Attempts),
            new Dictionary<Guid, PreparedImageRecord>(Images),
            new Dictionary<Guid, PublishEvidenceRecord>(Evidence),
            new Dictionary<Guid, StoredDeliveryLink>(Links),
            [.. Audit],
            new Dictionary<Guid, StoredMetaConnection>(Connections));

    private void Restore(Snapshot snapshot)
    {
        Approvals = snapshot.Approvals;
        Jobs = snapshot.Jobs;
        Attempts = snapshot.Attempts;
        Images = snapshot.Images;
        Evidence = snapshot.Evidence;
        Links = snapshot.Links;
        Audit = snapshot.Audit;
        Connections = snapshot.Connections;
    }

    private sealed record Snapshot(
        Dictionary<Guid, ApprovalRecord> Approvals,
        Dictionary<Guid, PublishJobRecord> Jobs,
        Dictionary<Guid, PublishAttemptRecord> Attempts,
        Dictionary<Guid, PreparedImageRecord> Images,
        Dictionary<Guid, PublishEvidenceRecord> Evidence,
        Dictionary<Guid, StoredDeliveryLink> Links,
        List<PublishAuditEntry> Audit,
        Dictionary<Guid, StoredMetaConnection> Connections);
}
