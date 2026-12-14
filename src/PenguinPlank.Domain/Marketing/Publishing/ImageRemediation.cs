namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The image remediation the Owner confirmed at approval (requirement 12.14).</summary>
/// <param name="Kind">The confirmed remediation, or <see langword="null"/> when the image needed none and the Owner confirmed the normalized preview.</param>
/// <param name="Parameters">The Owner-supplied parameters as a canonical string (for example the crop box or background colour). Empty when there are none.</param>
/// <param name="ConfirmedAtUtc">When the Owner confirmed the final preview.</param>
public sealed record ImageRemediation(ImageRemediationKind? Kind, string Parameters, DateTimeOffset ConfirmedAtUtc);
