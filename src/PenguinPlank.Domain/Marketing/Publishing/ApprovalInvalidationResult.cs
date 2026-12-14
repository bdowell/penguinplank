namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The outcome of evaluating an approval for invalidation.</summary>
public sealed record ApprovalInvalidationResult
{
    /// <summary>Creates the result.</summary>
    /// <param name="state">The approval state after evaluation.</param>
    /// <param name="triggers">Every trigger that applied, in precedence order. Empty when nothing changed.</param>
    public ApprovalInvalidationResult(ApprovalState state, IReadOnlyList<InvalidationTrigger> triggers)
    {
        ArgumentNullException.ThrowIfNull(triggers);

        State = state;
        Triggers = triggers;
    }

    /// <summary>Gets the state after evaluation.</summary>
    public ApprovalState State { get; }

    /// <summary>Gets every trigger that applied, in precedence order.</summary>
    public IReadOnlyList<InvalidationTrigger> Triggers { get; }

    /// <summary>Gets the first trigger, recorded in the audit log, or <see langword="null"/> when none applied.</summary>
    public InvalidationTrigger? Trigger => Triggers.Count > 0 ? Triggers[0] : null;

    /// <summary>Gets a value indicating whether this evaluation moved an Approved approval to Invalidated.</summary>
    public bool IsNewlyInvalidated => Triggers.Count > 0;
}
