using System.Globalization;

namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The image remediation the Owner confirmed at approval (requirement 12.14).</summary>
/// <remarks>
/// <para>
/// <see cref="Parameters"/> is part of the approval hash, so equivalent remediations must produce the same text. Build
/// it with <see cref="ForCrop"/> or <see cref="ForPad"/>, which write the canonical culture-invariant forms
/// <c>crop:x=10;y=20;w=300;h=400</c> and <c>pad:rgb=FFFFFF</c> (upper-case hexadecimal, no spaces). The public
/// constructor stays available for other remediations, but it does not canonicalize and does not check the text against a
/// <see cref="TransformPlan"/>; that check belongs to the approval step (follow-up G2-D).
/// </para>
/// </remarks>
public sealed record ImageRemediation
{
    /// <summary>Initializes a new instance of the <see cref="ImageRemediation"/> class.</summary>
    /// <param name="kind">The confirmed remediation, or <see langword="null"/> when the image needed none and the Owner confirmed the normalized preview.</param>
    /// <param name="parameters">The Owner-supplied parameters as a canonical string. Use <see cref="string.Empty"/> when there are none; never <see langword="null"/>.</param>
    /// <param name="confirmedAtUtc">When the Owner confirmed the final preview.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parameters"/> is <see langword="null"/>.</exception>
    public ImageRemediation(ImageRemediationKind? kind, string parameters, DateTimeOffset confirmedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        Kind = kind;
        Parameters = parameters;
        ConfirmedAtUtc = confirmedAtUtc;
    }

    /// <summary>Gets the confirmed remediation, or <see langword="null"/> when the image needed none.</summary>
    public ImageRemediationKind? Kind { get; }

    /// <summary>Gets the parameters text. Never <see langword="null"/>; empty when there are none.</summary>
    public string Parameters { get; }

    /// <summary>Gets when the Owner confirmed the final preview.</summary>
    public DateTimeOffset ConfirmedAtUtc { get; }

    /// <summary>Creates the remediation for an Owner-chosen crop with canonical parameters.</summary>
    /// <param name="cropBox">The crop rectangle in source pixels.</param>
    /// <param name="confirmedAtUtc">When the Owner confirmed the final preview.</param>
    /// <returns>A crop remediation whose parameters read <c>crop:x=..;y=..;w=..;h=..</c>.</returns>
    public static ImageRemediation ForCrop(CropBox cropBox, DateTimeOffset confirmedAtUtc)
    {
        string parameters = string.Create(
            CultureInfo.InvariantCulture,
            $"crop:x={cropBox.X};y={cropBox.Y};w={cropBox.Width};h={cropBox.Height}");
        return new ImageRemediation(ImageRemediationKind.Crop, parameters, confirmedAtUtc);
    }

    /// <summary>Creates the remediation for an Owner-chosen padding colour with canonical parameters.</summary>
    /// <param name="background">The background colour.</param>
    /// <param name="confirmedAtUtc">When the Owner confirmed the final preview.</param>
    /// <returns>A pad remediation whose parameters read <c>pad:rgb=RRGGBB</c>.</returns>
    public static ImageRemediation ForPad(BackgroundColor background, DateTimeOffset confirmedAtUtc)
    {
        string parameters = string.Create(
            CultureInfo.InvariantCulture,
            $"pad:rgb={background.Red:X2}{background.Green:X2}{background.Blue:X2}");
        return new ImageRemediation(ImageRemediationKind.Pad, parameters, confirmedAtUtc);
    }
}
