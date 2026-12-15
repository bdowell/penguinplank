namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The outcome of an expired-lease takeover.</summary>
public enum TakeoverOutcome
{
    /// <summary>The lease was settled: the abandoned attempt got a definite outcome, the status event was applied and the fencing token was incremented.</summary>
    TakenOver = 0,

    /// <summary>The job does not exist.</summary>
    NotFound = 1,

    /// <summary>The lease has not expired (or no lease is held). Nothing changed.</summary>
    LeaseNotExpired = 2,

    /// <summary>
    /// The job changed since the caller read it (version, fencing token, attempt id, or the attempt's publish-call state
    /// no longer supports the decided event). Nothing changed. The caller must re-read and decide again.
    /// </summary>
    StaleRead = 3,

    /// <summary>The status machine rejects the event for the job's status. Nothing changed. The caller must never fall back to the re-run event.</summary>
    IllegalTransition = 4,
}
