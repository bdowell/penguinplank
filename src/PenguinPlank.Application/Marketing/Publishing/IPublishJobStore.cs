using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The persistence boundary for publish jobs and their attempts. Every claim, takeover and claimed write is one
/// atomic operation that the store applies conditionally, so concurrent workers cannot both win and a stale worker
/// cannot write.
/// </summary>
/// <remarks>
/// <para>
/// Status changes are always applied through <see cref="PublishStatusMachine"/>; no method accepts a target status. An
/// illegal transition changes nothing and is reported as <see cref="StoreWriteStatus.IllegalTransition"/>.
/// </para>
/// <para>
/// Every claimed write takes the <see cref="PublishClaim"/> and returns <see cref="StoreWriteStatus.LeaseLost"/> unless
/// <see cref="FencingPolicy.Accept"/> agrees with the job's current fencing token and attempt id (uninitialised values
/// never authorise a write). A composite write (status plus attempt, outcome plus status) is all or nothing.
/// </para>
/// <para>No method exposes <see cref="IQueryable"/> or any persistence type.</para>
/// </remarks>
public interface IPublishJobStore
{
    /// <summary>
    /// Claims a Scheduled job: applies the claim event through the status machine, increments the fencing token,
    /// starts a new attempt and takes the lease, as one atomic operation. Exactly one of several concurrent callers wins.
    /// </summary>
    /// <param name="request">The claim request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The claim with a NEW fencing token and the attempt it started, or a typed not-claimed reason.</returns>
    Task<ClaimResult> TryClaimAsync(ClaimRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Claims a job in <see cref="PublishStatus.PublishingOutcomeUnknown"/> for reconciliation. It increments the fencing
    /// token and takes the lease, applies no status event and starts no new attempt: the claim names the attempt being
    /// reconciled. Refused while another worker holds an unexpired lease.
    /// </summary>
    /// <param name="request">The reconciliation claim request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The claim, or a typed not-claimed reason.</returns>
    Task<ClaimResult> TryClaimForReconciliationAsync(ReconciliationClaimRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Settles a job whose lease expired. The takeover wins only when the job still has the observed fencing token,
    /// attempt id and version, the lease has expired and the abandoned attempt still supports the decided event, so a
    /// decision made from a stale read cannot win after the original worker wrote. On success the abandoned attempt gets
    /// a definite outcome, the lease-expiry event is applied through the status machine and the fencing token is incremented.
    /// </summary>
    /// <param name="request">The takeover request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The takeover result, including the attempt as read at that moment.</returns>
    Task<TakeoverResult> TryTakeOverExpiredLeaseAsync(TakeoverRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically writes <see cref="PublishAttemptRecord.PublishCallStartedAtUtc"/> AND applies
    /// <see cref="PublishEvent.PublishStarted"/>. Both or neither. Refused with <see cref="StoreWriteStatus.LeaseLost"/>
    /// when the lease has expired, so an expired worker aborts before sending.
    /// </summary>
    /// <param name="claim">The caller's claim.</param>
    /// <param name="startedAtUtc">The current instant; recorded as the call start.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The write result.</returns>
    Task<StoreWriteResult> RecordPublishCallStartedAsync(PublishClaim claim, DateTimeOffset startedAtUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Durably records remote identifiers on the attempt and the job. Each value is write-once. The values survive
    /// prepared-image purge and are not tied to image retention.
    /// </summary>
    /// <param name="claim">The caller's claim.</param>
    /// <param name="remoteIds">The identifiers to record.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The write result; <see cref="StoreWriteStatus.Conflict"/> when a different value is already stored or the attempt already has an outcome.</returns>
    Task<StoreWriteResult> RecordRemoteIdsAsync(PublishClaim claim, RemoteIdWrite remoteIds, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically records the attempt outcome, applies the status event, releases the lease and commits any remote ids
    /// carried by the write. A second outcome for an attempt is refused, except that a reconciliation event may resolve
    /// an uncertain outcome. The store re-checks <see cref="OutcomeEventPairing"/> against the STORED attempt (whether
    /// its publish call started, and whether any remote post id exists) and returns
    /// <see cref="StoreWriteStatus.Invalid"/> without changing state when the outcome and event do not belong together,
    /// so an uncertain outcome can never be written with a retry, give-up or hold event. The events that lead to
    /// Published (<see cref="PublishEvent.RemoteIdConfirmed"/>, <see cref="PublishEvent.ReconcileMatched"/>) are refused
    /// with <see cref="StoreWriteStatus.Invalid"/>: use <see cref="CompletePublicationAsync"/>.
    /// </summary>
    /// <param name="claim">The caller's claim.</param>
    /// <param name="outcome">The outcome and status event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The write result with the new job status.</returns>
    Task<StoreWriteResult> RecordOutcomeAsync(PublishClaim claim, OutcomeWrite outcome, CancellationToken cancellationToken);

    /// <summary>
    /// Completes a publication in ONE transaction: the job moves to Published through <see cref="PublishStatusMachine"/>
    /// with <c>TerminalAtUtc</c>, the attempt outcome is recorded (Succeeded; an uncertain outcome resolves once),
    /// the write-once remote identifiers are merged, the evidence publication fields are set when known, the audit entry
    /// is appended and the lease is released. All of it or none of it. The operation persists data the caller already
    /// obtained and makes no external call. Worker paths are conditional on the fencing token and attempt id
    /// (<see cref="StoreWriteStatus.LeaseLost"/> otherwise); the Owner path checks the expected row version, is refused
    /// while a lease is held and increments the fencing token.
    /// </summary>
    /// <remarks>
    /// <see cref="RecordOutcomeAsync"/> and <see cref="ApplyOwnerEventAsync"/> refuse the events that lead to Published
    /// (<c>RemoteIdConfirmed</c>, <c>ReconcileMatched</c>, <c>OwnerResolvedPublished</c>) with
    /// <see cref="StoreWriteStatus.Invalid"/>, so this is the only way a job becomes Published.
    /// </remarks>
    /// <param name="completion">The completion.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Ok with <see cref="PublishStatus.Published"/>, or LeaseLost, Conflict, NotFound, IllegalTransition or Invalid with nothing changed.</returns>
    Task<StoreWriteResult> CompletePublicationAsync(PublicationCompletion completion, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically records <see cref="AttemptOutcome.ReconciledNoMatch"/> on the reconciled attempt AND applies
    /// <see cref="PublishEvent.ReconcileNoMatch"/>. Both or neither. Fails with
    /// <see cref="StoreWriteStatus.RepeatBudgetSpent"/> when any attempt of the job and destination already has that outcome.
    /// </summary>
    /// <param name="claim">The caller's reconciliation claim.</param>
    /// <param name="write">The reconciliation data.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The write result.</returns>
    Task<StoreWriteResult> RecordReconciledNoMatchAsync(PublishClaim claim, ReconciledNoMatchWrite write, CancellationToken cancellationToken);

    /// <summary>
    /// Applies an Owner or system event that needs no claim. Refused while a lease is held or when the job changed
    /// since the caller read it. A successful event increments the fencing token, so a worker that holds an older claim
    /// gets <see cref="StoreWriteStatus.LeaseLost"/> on its next write. <see cref="PublishEvent.OwnerResolvedPublished"/>
    /// is refused with <see cref="StoreWriteStatus.Invalid"/>: the Owner's confirmation of a publication goes through
    /// <see cref="CompletePublicationAsync"/> so the evidence and audit entry are written with it.
    /// </summary>
    /// <param name="change">The status change.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The write result.</returns>
    Task<StoreWriteResult> ApplyOwnerEventAsync(OwnerStatusChange change, CancellationToken cancellationToken);

    /// <summary>Reads a job.</summary>
    /// <param name="jobId">The job id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The job, or <see langword="null"/>.</returns>
    Task<PublishJobRecord?> GetJobAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>Reads the job of an approval.</summary>
    /// <param name="approvalId">The approval id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The job, or <see langword="null"/>.</returns>
    Task<PublishJobRecord?> GetJobByApprovalAsync(Guid approvalId, CancellationToken cancellationToken);

    /// <summary>Reads one attempt of a job.</summary>
    /// <param name="jobId">The job id.</param>
    /// <param name="attemptId">The attempt id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The attempt, or <see langword="null"/>.</returns>
    Task<PublishAttemptRecord?> GetAttemptAsync(Guid jobId, Guid attemptId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the attempts of ONE job and ONE destination, ordered by attempt number. This is the only history read, so a
    /// caller cannot pass a mixed history to a retry, repeat or reconciliation policy
    /// (<see cref="AttemptHistoryScope"/>).
    /// </summary>
    /// <param name="jobId">The job id.</param>
    /// <param name="destination">The destination account id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The attempts of that job and destination only.</returns>
    Task<IReadOnlyList<PublishAttemptRecord>> GetAttemptHistoryAsync(Guid jobId, string destination, CancellationToken cancellationToken);
}
