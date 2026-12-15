namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>Whether a claim attempt won.</summary>
public enum ClaimOutcome
{
    /// <summary>This caller won the claim and holds a new fencing token.</summary>
    Claimed = 0,

    /// <summary>Another worker holds an unexpired lease.</summary>
    LeaseHeld = 1,

    /// <summary>The job's next-attempt time has not been reached.</summary>
    NotDue = 2,

    /// <summary>The status machine rejects the claim event for the job's current status.</summary>
    IllegalTransition = 3,

    /// <summary>The job does not exist.</summary>
    NotFound = 4,
}
