using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The proof a worker holds that it owns a job's current attempt. Every claimed write presents it, and the store
/// accepts the write only when <see cref="FencingPolicy.Accept"/> agrees. The claim is a plain value so a store can
/// also be shown an uninitialised or stale one and must reject it.
/// </summary>
/// <param name="JobId">The publish job.</param>
/// <param name="AttemptId">The attempt this claim started (or, for a reconciliation claim, the attempt being reconciled).</param>
/// <param name="FencingToken">The fencing token the store issued with this claim.</param>
/// <param name="LeaseExpiresAtUtc">When the lease of this claim ends.</param>
public sealed record PublishClaim(Guid JobId, Guid AttemptId, long FencingToken, DateTimeOffset LeaseExpiresAtUtc)
{
    /// <summary>Gets a value indicating whether the token is greater than zero and the job and attempt ids are not empty.</summary>
    public bool IsInitialised => FencingToken > 0 && AttemptId != Guid.Empty && JobId != Guid.Empty;
}
