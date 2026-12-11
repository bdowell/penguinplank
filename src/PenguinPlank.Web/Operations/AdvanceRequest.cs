namespace PenguinPlank.Web.Operations;

/// <summary>One request to move a production line to its next stage.</summary>
/// <param name="Line">The line as last loaded; its next stage and version token are used.</param>
/// <param name="IdempotencyKey">The key that lets the server apply a retried request at most once.</param>
/// <param name="OverrideReason">The Owner's reason for overriding the wait period, or <see langword="null"/>.</param>
/// <param name="Note">An optional note kept in the line history.</param>
public sealed record AdvanceRequest(BoardLine Line, string IdempotencyKey, string? OverrideReason, string? Note = null);
