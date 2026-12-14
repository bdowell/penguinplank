namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>One rule a draft breaks before approval.</summary>
/// <param name="Code">The stable code.</param>
/// <param name="Message">An Owner-readable sentence that names the rule.</param>
/// <param name="StaleRule">The stale rule that applied, only for <see cref="ApprovalViolationCode.ContentStale"/>.</param>
public sealed record ApprovalViolation(ApprovalViolationCode Code, string Message, StaleRule? StaleRule = null);
