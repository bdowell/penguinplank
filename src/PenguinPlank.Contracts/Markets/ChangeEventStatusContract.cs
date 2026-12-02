namespace PenguinPlank.Contracts.Markets;

/// <summary>
/// The request body for <c>POST /api/v1/events/{id}/status</c>. The current version travels in the
/// <c>If-Match</c> header.
/// </summary>
public sealed record ChangeEventStatusContract
{
    /// <summary>The requested status: Planned, Applied, Accepted, InProgress, Closed or Canceled.</summary>
    public string? Status { get; init; }
}
