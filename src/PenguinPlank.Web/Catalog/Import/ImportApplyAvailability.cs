namespace PenguinPlank.Web.Catalog.Import;

/// <summary>Whether the apply action is enabled, and the reason when it is not.</summary>
/// <param name="CanApply"><see langword="true"/> when the Owner may start an apply.</param>
/// <param name="Reason">Why the action is disabled, or <see langword="null"/> when it is enabled.</param>
public sealed record ImportApplyAvailability(bool CanApply, string? Reason);
