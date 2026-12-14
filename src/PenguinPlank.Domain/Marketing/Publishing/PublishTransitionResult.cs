namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The outcome of applying a <see cref="PublishEvent"/> to a <see cref="PublishStatus"/>: either the new status, or a
/// rejection that names the illegal transition.
/// </summary>
public sealed record PublishTransitionResult
{
    private PublishTransitionResult(PublishStatus from, PublishEvent publishEvent, PublishStatus? newStatus)
    {
        From = from;
        Event = publishEvent;
        NewStatus = newStatus;
    }

    /// <summary>Gets the status the event was applied to.</summary>
    public PublishStatus From { get; }

    /// <summary>Gets the event that was applied.</summary>
    public PublishEvent Event { get; }

    /// <summary>Gets the new status, or <see langword="null"/> when the transition was rejected.</summary>
    public PublishStatus? NewStatus { get; }

    /// <summary>Gets a value indicating whether the transition is allowed.</summary>
    public bool IsAllowed => NewStatus.HasValue;

    /// <summary>Gets a caller-safe message naming the illegal transition, or <see langword="null"/> when allowed.</summary>
    public string? RejectionMessage =>
        IsAllowed ? null : $"Illegal publish status transition: {From} cannot accept {Event}.";

    /// <summary>Creates an allowed result.</summary>
    /// <param name="from">The status the event was applied to.</param>
    /// <param name="publishEvent">The applied event.</param>
    /// <param name="newStatus">The resulting status.</param>
    /// <returns>The result.</returns>
    public static PublishTransitionResult Allowed(PublishStatus from, PublishEvent publishEvent, PublishStatus newStatus) =>
        new(from, publishEvent, newStatus);

    /// <summary>Creates a rejected result.</summary>
    /// <param name="from">The status the event was applied to.</param>
    /// <param name="publishEvent">The rejected event.</param>
    /// <returns>The result.</returns>
    public static PublishTransitionResult Rejected(PublishStatus from, PublishEvent publishEvent) =>
        new(from, publishEvent, null);
}
