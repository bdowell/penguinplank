namespace PenguinPlank.Web.Markets;

/// <summary>
/// Decides which status buttons the Event details page offers. The server remains the authority on legal
/// transitions; this only avoids offering buttons that can never succeed.
/// </summary>
/// <remarks>
/// Cancel is a separate action because it reports the stock still to return. Closing is part of the
/// reconciliation workflow and is not offered here.
/// </remarks>
public static class EventStatusActions
{
    /// <summary>The Event status label of a planned Event.</summary>
    public const string Planned = "Planned";

    /// <summary>The Event status label of an Event whose application was submitted.</summary>
    public const string Applied = "Applied";

    /// <summary>The Event status label of an accepted Event.</summary>
    public const string Accepted = "Accepted";

    /// <summary>The Event status label of an Event that is under way.</summary>
    public const string InProgress = "InProgress";

    /// <summary>The Event status label of a closed Event.</summary>
    public const string Closed = "Closed";

    /// <summary>The Event status label of a canceled Event.</summary>
    public const string Canceled = "Canceled";

    /// <summary>Gets the statuses a status-change button may request from <paramref name="status"/>.</summary>
    /// <param name="status">The current status label.</param>
    /// <returns>The target status labels, in display order.</returns>
    public static IReadOnlyList<string> NextStatuses(string? status) => Normalize(status) switch
    {
        Planned => [Applied, Accepted],
        Applied => [Planned, Accepted],
        Accepted => [InProgress],
        _ => [],
    };

    /// <summary>Determines whether no further change is possible.</summary>
    /// <param name="status">The current status label.</param>
    /// <returns><see langword="true"/> for a closed or canceled Event.</returns>
    public static bool IsFinal(string? status) => Normalize(status) is Closed or Canceled;

    /// <summary>Determines whether packing, allocation, and returns can still be recorded.</summary>
    /// <param name="status">The current status label.</param>
    /// <returns><see langword="true"/> unless the Event is final.</returns>
    public static bool AllowsStockMovement(string? status) => !IsFinal(status);

    /// <summary>Gets the button text for a status change.</summary>
    /// <param name="target">The target status label.</param>
    /// <returns>The button text.</returns>
    public static string Label(string target) => target switch
    {
        Planned => "Withdraw application (back to Planned)",
        Applied => "Mark as applied",
        Accepted => "Mark as accepted",
        InProgress => "Start event (In progress)",
        _ => $"Change status to {target}",
    };

    private static string Normalize(string? status) =>
        string.IsNullOrWhiteSpace(status) ? Planned : status.Trim();
}
