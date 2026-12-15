namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The outcome of withdrawing or invalidating an approval.</summary>
public enum ApprovalChangeOutcome
{
    /// <summary>The approval state changed and its job was updated in the same operation.</summary>
    Changed = 0,

    /// <summary>The approval does not exist.</summary>
    NotFound = 1,

    /// <summary>The approval is not Pending or Approved, so it cannot change. Nothing was written.</summary>
    NotLive = 2,

    /// <summary>The job cannot be cancelled in its current status (a worker holds it, or it is Published). Nothing was written.</summary>
    JobNotCancellable = 3,
}
