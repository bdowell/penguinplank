namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The outcome class of a publishing store write. Expected rejections are values, not exceptions.</summary>
public enum StoreWriteStatus
{
    /// <summary>The write was applied in full.</summary>
    Ok = 0,

    /// <summary>
    /// The presented claim is stale: the fencing token or attempt id no longer equals the job's current values, or a
    /// value is uninitialised (<see cref="Domain.Marketing.Publishing.FencingPolicy"/>), or the lease has expired.
    /// Nothing was written. The worker must stop.
    /// </summary>
    LeaseLost = 1,

    /// <summary>The write conflicts with stored state (a write-once value already differs, or the expected version changed). Nothing was written.</summary>
    Conflict = 2,

    /// <summary>The job, attempt or approval does not exist. Nothing was written.</summary>
    NotFound = 3,

    /// <summary>The job's single automatic repeat is already spent, so no further <c>ReconciledNoMatch</c> can be recorded. Nothing was written.</summary>
    RepeatBudgetSpent = 4,

    /// <summary>The status machine rejected the event for the job's current status. Nothing was written.</summary>
    IllegalTransition = 5,

    /// <summary>The request itself is inconsistent (for example a hold without a reason). Nothing was written.</summary>
    Invalid = 6,
}
