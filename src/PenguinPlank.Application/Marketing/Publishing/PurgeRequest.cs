using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>A request to purge one prepared image.</summary>
/// <param name="ImageId">The image.</param>
/// <param name="NowUtc">The current instant, from the caller's <see cref="TimeProvider"/>.</param>
/// <param name="Retention">The retention period (<c>PreparedImageRetentionDays</c>); not negative.</param>
/// <param name="AuditEntryId">
/// The id of the audit entry written by <see cref="PurgeMarkMode.BytesConfirmedMissing"/>; required (not empty) for that mode and
/// ignored otherwise.
/// </param>
public sealed record PurgeRequest(Guid ImageId, DateTimeOffset NowUtc, TimeSpan Retention, Guid AuditEntryId = default)
{
    /// <summary>The event type prefix of the audit entry written when an image is marked purged because its bytes are missing.</summary>
    public const string BytesMissingAuditEventType = "ImagePurgedBytesMissing";

    /// <summary>Gets the event type of the bytes-missing audit entry of one image (the prefix, a colon and the 32-digit image id).</summary>
    /// <param name="imageId">The image.</param>
    /// <returns>The event type; shorter than <see cref="PublishAuditEntry.MaximumEventTypeLength"/>.</returns>
    public static string BytesMissingAuditEventTypeFor(Guid imageId) => $"{BytesMissingAuditEventType}:{imageId:N}";

    /// <summary>
    /// Builds the audit entry of a <see cref="PurgeMarkMode.BytesConfirmedMissing"/> mark. The entry names no approval or job
    /// (the image is the subject). The image id is in the event type (<see cref="BytesMissingAuditEventTypeFor"/>), because
    /// <see cref="PublishingRedactor"/> removes identifiers from the detail text. The detail records the reasons the policy would
    /// have retained the image with, so a reference that was overridden stays visible.
    /// </summary>
    /// <param name="overriddenReasons">The retention reasons the policy reported, empty when it found none.</param>
    /// <returns>The system audit entry.</returns>
    /// <exception cref="InvalidOperationException"><see cref="AuditEntryId"/> is empty.</exception>
    public PublishAuditEntry ToBytesMissingAuditEntry(IReadOnlyList<PurgeRetentionReason> overriddenReasons)
    {
        ArgumentNullException.ThrowIfNull(overriddenReasons);
        if (AuditEntryId == Guid.Empty)
        {
            throw new InvalidOperationException("The bytes-missing mark needs an audit entry id.");
        }

        string overridden = overriddenReasons.Count == 0 ? "none" : string.Join(',', overriddenReasons.Select(reason => reason.ToString()).Order(StringComparer.Ordinal));
        return new PublishAuditEntry(
            AuditEntryId,
            NowUtc,
            PublishAuditActorType.System,
            actorId: null,
            BytesMissingAuditEventTypeFor(ImageId),
            approvalId: null,
            jobId: null,
            $"Prepared image marked purged because its bytes are confirmed missing. Overridden retention reasons: {overridden}.");
    }
}
