namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>One remediation choice shown to the Owner. No choice is ever pre-selected.</summary>
/// <param name="Kind">The kind of remediation.</param>
/// <param name="IsSelected">Whether the choice is pre-selected. Always false.</param>
public sealed record ImageRemediationChoice(ImageRemediationKind Kind, bool IsSelected = false);
