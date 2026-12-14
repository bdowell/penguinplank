namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The immutable content the Owner approves for one platform. It holds only planner public data and the
/// image binding; nothing about orders, buyers, costs or notes.
/// </summary>
/// <remarks>
/// The acknowledged warning codes are stored sorted and distinct, so their input order never matters. Value
/// equality of the list is by reference; compare content through <see cref="ApprovalContentHasher.Hash"/>.
/// </remarks>
public sealed record ApprovalContent
{
    /// <summary>Creates the content.</summary>
    /// <param name="platform">The destination platform.</param>
    /// <param name="caption">The final caption.</param>
    /// <param name="preparedImage">The prepared image reference and checksum.</param>
    /// <param name="plannedAtUtc">The planned publication instant.</param>
    /// <param name="sourceType">The draft's source type.</param>
    /// <param name="sourceId">The draft's source identifier.</param>
    /// <param name="postIntent">The Owner-confirmed intent, or <see langword="null"/> when the source is not an event.</param>
    /// <param name="acknowledgedWarningCodes">The warning codes the Owner acknowledged. Order and duplicates are ignored.</param>
    /// <param name="remediation">The confirmed image remediation.</param>
    public ApprovalContent(
        PublishingPlatform platform,
        string caption,
        PreparedImageRef preparedImage,
        DateTimeOffset plannedAtUtc,
        SocialSourceType sourceType,
        Guid sourceId,
        PostIntent? postIntent,
        IEnumerable<SocialWarningCode> acknowledgedWarningCodes,
        ImageRemediation remediation)
    {
        ArgumentNullException.ThrowIfNull(caption);
        ArgumentNullException.ThrowIfNull(preparedImage);
        ArgumentNullException.ThrowIfNull(acknowledgedWarningCodes);
        ArgumentNullException.ThrowIfNull(remediation);

        Platform = platform;
        Caption = caption;
        PreparedImage = preparedImage;
        PlannedAtUtc = plannedAtUtc.ToUniversalTime();
        SourceType = sourceType;
        SourceId = sourceId;
        PostIntent = postIntent;
        AcknowledgedWarningCodes = [.. acknowledgedWarningCodes.Distinct().Order()];
        Remediation = remediation;
    }

    /// <summary>Gets the destination platform.</summary>
    public PublishingPlatform Platform { get; }

    /// <summary>Gets the final caption.</summary>
    public string Caption { get; }

    /// <summary>Gets the prepared image reference and checksum.</summary>
    public PreparedImageRef PreparedImage { get; }

    /// <summary>Gets the planned publication instant, in UTC.</summary>
    public DateTimeOffset PlannedAtUtc { get; }

    /// <summary>Gets the draft's source type.</summary>
    public SocialSourceType SourceType { get; }

    /// <summary>Gets the draft's source identifier.</summary>
    public Guid SourceId { get; }

    /// <summary>Gets the Owner-confirmed post intent, or <see langword="null"/> when none applies.</summary>
    public PostIntent? PostIntent { get; }

    /// <summary>Gets the acknowledged warning codes, sorted and distinct.</summary>
    public IReadOnlyList<SocialWarningCode> AcknowledgedWarningCodes { get; }

    /// <summary>Gets the confirmed image remediation.</summary>
    public ImageRemediation Remediation { get; }
}
