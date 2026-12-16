namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The three ways a job becomes Published. Each is one atomic <see cref="PublicationCompletion"/>.</summary>
public enum PublicationCompletionPath
{
    /// <summary>A worker's publish call succeeded and the remote id is confirmed (<c>RemoteIdConfirmed</c>). Needs the worker's claim.</summary>
    WorkerSuccess = 0,

    /// <summary>A reconciliation read found the post (<c>ReconcileMatched</c> from <c>PublishingOutcomeUnknown</c>). Needs the reconciliation claim.</summary>
    ReconciliationMatch = 1,

    /// <summary>The Owner confirmed the publication (<c>OwnerResolvedPublished</c>). Needs no claim, the job's row version and no held lease.</summary>
    OwnerConfirmed = 2,
}
