using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The result of a claim attempt: the claim and the attempt it started, or a typed "not claimed" reason.</summary>
public sealed record ClaimResult
{
    private ClaimResult(ClaimOutcome outcome, PublishClaim? claim, PublishAttemptRecord? attempt, PublishStatus? jobStatus, string? message)
    {
        Outcome = outcome;
        Claim = claim;
        Attempt = attempt;
        JobStatus = jobStatus;
        Message = message;
    }

    /// <summary>Gets the outcome.</summary>
    public ClaimOutcome Outcome { get; }

    /// <summary>Gets the claim, set only when <see cref="Outcome"/> is <see cref="ClaimOutcome.Claimed"/>.</summary>
    public PublishClaim? Claim { get; }

    /// <summary>Gets the attempt the claim started (or is reconciling), set only when claimed.</summary>
    public PublishAttemptRecord? Attempt { get; }

    /// <summary>Gets the job status after the claim, or the current status for a refusal when known.</summary>
    public PublishStatus? JobStatus { get; }

    /// <summary>Gets a caller-safe message for a refusal.</summary>
    public string? Message { get; }

    /// <summary>Gets a value indicating whether the claim was won.</summary>
    public bool IsClaimed => Outcome == ClaimOutcome.Claimed;

    /// <summary>Creates a won-claim result.</summary>
    /// <param name="claim">The claim.</param>
    /// <param name="attempt">The attempt.</param>
    /// <param name="jobStatus">The job status after the claim.</param>
    /// <returns>The result.</returns>
    public static ClaimResult Won(PublishClaim claim, PublishAttemptRecord attempt, PublishStatus jobStatus)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(attempt);
        return new ClaimResult(ClaimOutcome.Claimed, claim, attempt, jobStatus, null);
    }

    /// <summary>Creates a not-claimed result.</summary>
    /// <param name="outcome">The reason; must not be <see cref="ClaimOutcome.Claimed"/>.</param>
    /// <param name="jobStatus">The job's current status, when known.</param>
    /// <param name="message">A caller-safe message.</param>
    /// <returns>The result.</returns>
    public static ClaimResult NotClaimed(ClaimOutcome outcome, PublishStatus? jobStatus, string message)
    {
        if (outcome == ClaimOutcome.Claimed)
        {
            throw new ArgumentException("A not-claimed result needs a refusal reason.", nameof(outcome));
        }

        return new ClaimResult(outcome, null, null, jobStatus, message);
    }
}
