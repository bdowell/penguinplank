namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The immutable record of what the Owner approved: the content, its hash, the approval time and the
/// fingerprint the invalidation policy compares against. It has no mutator.
/// </summary>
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
    /// <param name="content">The approved content.</param>
    /// <param name="approvedAtUtc">When the Owner approved.</param>
    /// <param name="fingerprint">The fingerprint of the draft and facts at approval.</param>
    /// <returns>The snapshot.</returns>
    public static ApprovalSnapshot Create(ApprovalContent content, DateTimeOffset approvedAtUtc, InvalidationFingerprint fingerprint)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fingerprint);

        return new ApprovalSnapshot(content, ApprovalContentHasher.Hash(content), approvedAtUtc.ToUniversalTime(), fingerprint);
    }
}
