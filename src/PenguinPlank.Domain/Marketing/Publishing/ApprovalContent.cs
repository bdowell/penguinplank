namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The immutable content the Owner approves for one platform. It holds only planner public data and the
/// image binding; nothing about orders, buyers, costs or notes.
/// </summary>
/// <remarks>
/// Naming: the older <c>PenguinPlank.Domain.Publishing</c> entities (<c>PublishingApproval</c>, <c>PublishingDraft</c>,
/// <c>PublishingResult</c>) are earlier design-only entities. This type and <see cref="ApprovalSnapshot"/> are the approval
/// snapshot model used by G2; they are unrelated types, not a replacement or wrapper of those entities.
/// <para>
/// The caption and the remediation parameters must be well-formed UTF-16. A lone surrogate is rejected with an
/// <see cref="ArgumentException"/>, because UTF-8 encoding would otherwise turn it into U+FFFD and give two different
/// texts the same hash.
/// </para>
/// <para>
/// The acknowledged warning codes are stored sorted and distinct, so their input order never matters. Value
/// equality of the list is by reference; compare content through <see cref="ApprovalContentHasher.Hash"/>.
/// </para>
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

        if (!Utf16Text.IsWellFormed(caption))
        {
            throw new ArgumentException("The caption contains invalid UTF-16 (a lone surrogate).", nameof(caption));
        }

        if (!Utf16Text.IsWellFormed(remediation.Parameters))
        {
            throw new ArgumentException("The remediation parameters contain invalid UTF-16 (a lone surrogate).", nameof(remediation));
        }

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
