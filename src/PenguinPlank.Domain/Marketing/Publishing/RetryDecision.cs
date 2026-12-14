namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>A retry decision with the backoff step for a retry.</summary>
/// <param name="Kind">The decision.</param>
/// <param name="BackoffStep">The zero-based backoff step for <see cref="RetryDecisionKind.RetryNow"/>; zero otherwise.</param>
public readonly record struct RetryDecision(RetryDecisionKind Kind, int BackoffStep)
{
    /// <summary>Gets a decision to reconcile.</summary>
    public static RetryDecision Reconcile { get; } = new(RetryDecisionKind.Reconcile, 0);

    /// <summary>Gets a decision to give up.</summary>
    public static RetryDecision GiveUp { get; } = new(RetryDecisionKind.GiveUp, 0);

    /// <summary>Gets a decision that the post is already published.</summary>
    public static RetryDecision AlreadyPublished { get; } = new(RetryDecisionKind.AlreadyPublished, 0);

    /// <summary>Creates a retry decision.</summary>
    /// <param name="backoffStep">The zero-based backoff step.</param>
    /// <returns>The decision.</returns>
    public static RetryDecision RetryNow(int backoffStep) => new(RetryDecisionKind.RetryNow, backoffStep);
}
