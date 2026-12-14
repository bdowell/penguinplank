namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>A rejected remediation request.</summary>
/// <param name="Reason">The reason for the rejection.</param>
/// <param name="ViolatedLimit">The violated limit, when the reason concerns a limit.</param>
/// <param name="Message">An Owner-readable message.</param>
public sealed record ImageRemediationRejection(ImageRemediationRejectionReason Reason, ImageLimit? ViolatedLimit, string Message);
