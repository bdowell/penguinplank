namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The immutable record of what the Owner approved: the content, its hash, the approval time and the
/// fingerprint the invalidation policy compares against. It has no mutator.
/// </summary>
/// <remarks>
/// Naming: the older <c>PenguinPlank.Domain.Publishing</c> entities (<c>PublishingApproval</c>, <c>PublishingDraft</c>,
/// <c>PublishingResult</c>) are earlier design-only entities. This class is the approval snapshot used by G2 and is
/// unrelated to them. The snapshot is deeply immutable: the content copies its warning codes and the fingerprint copies
/// its photo list.
/// </remarks>
public sealed class ApprovalSnapshot
{
    private ApprovalSnapshot(
        ApprovalContent content,
        string contentHash,
        DateTimeOffset approvedAtUtc,
        InvalidationFingerprint fingerprint)
    {
        Content = content;
        ContentHash = contentHash;
        ApprovedAtUtc = approvedAtUtc;
        Fingerprint = fingerprint;
    }

    /// <summary>Gets the approved content.</summary>
    public ApprovalContent Content { get; }

    /// <summary>Gets the SHA-256 of the content, as computed by <see cref="ApprovalContentHasher"/>.</summary>
    public string ContentHash { get; }

    /// <summary>Gets when the Owner approved, in UTC.</summary>
    public DateTimeOffset ApprovedAtUtc { get; }

    /// <summary>Gets the fingerprint of the draft and facts at approval.</summary>
    public InvalidationFingerprint Fingerprint { get; }

    /// <summary>Creates a snapshot and computes its content hash.</summary>
    /// <remarks>
    /// Like the other Domain value types (for example <see cref="PreparedImageRef"/>), a violated precondition throws an
    /// <see cref="ArgumentException"/>. The fingerprint must agree with the content on the caption (ordinal), the platform
    /// and the planned instant; otherwise the snapshot would later judge staleness against something other than what the
    /// Owner approved.
    /// </remarks>
    /// <param name="content">The approved content.</param>
    /// <param name="approvedAtUtc">When the Owner approved.</param>
    /// <param name="fingerprint">The fingerprint of the draft and facts at approval.</param>
    /// <returns>The snapshot.</returns>
    /// <exception cref="ArgumentException">The fingerprint's caption, platform or planned instant differs from the content.</exception>
    public static ApprovalSnapshot Create(ApprovalContent content, DateTimeOffset approvedAtUtc, InvalidationFingerprint fingerprint)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fingerprint);
        if (!string.Equals(content.Caption, fingerprint.Caption, StringComparison.Ordinal))
        {
            throw new ArgumentException("The fingerprint caption must equal the content caption.", nameof(fingerprint));
        }

        if (content.Platform != fingerprint.Platform)
        {
            throw new ArgumentException("The fingerprint platform must equal the content platform.", nameof(fingerprint));
        }

        if (content.PlannedAtUtc != fingerprint.PlannedAtUtc.ToUniversalTime())
        {
            throw new ArgumentException("The fingerprint planned time must equal the content planned time.", nameof(fingerprint));
        }

        return new ApprovalSnapshot(content, ApprovalContentHasher.Hash(content), approvedAtUtc.ToUniversalTime(), fingerprint);
    }
}
