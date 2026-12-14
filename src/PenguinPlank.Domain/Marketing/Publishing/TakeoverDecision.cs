namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The decision a second worker applies when it meets a claimed attempt. The numeric values are pinned.</summary>
public enum TakeoverDecision
{
    /// <summary>The lease has not expired; the original worker still owns the attempt and nothing is taken over.</summary>
    LeaseHeld = 0,

    /// <summary>The lease expired and no publish call was started. The job may return to Scheduled and be re-checked.</summary>
    ReRunSafe = 1,

    /// <summary>The lease expired and a started publish call has no recorded outcome. The job goes to reconciliation; no publish call is repeated.</summary>
    OutcomeUnknown = 2,
}
