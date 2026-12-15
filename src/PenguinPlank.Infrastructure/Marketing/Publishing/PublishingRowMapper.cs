using System.Globalization;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>Maps stored rows to the Application and Domain records. No EF type leaves a store through these methods.</summary>
internal static class PublishingRowMapper
{
    private const char ListSeparator = ',';

    public static PublishJobRecord ToRecord(StoredPublishJob job, PublishingPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(job);
        return new PublishJobRecord(
            job.Id,
            job.ApprovalId,
            platform,
            job.Status,
            job.HoldReason,
            job.FencingToken,
            job.CurrentAttemptId,
            job.ClaimedAtUtc,
            job.LeaseExpiresAtUtc,
            job.NextAttemptAtUtc,
            job.FailedAtUtc,
            job.TerminalAtUtc,
            job.RemoteContainerId,
            job.RemotePostId,
            job.RemotePostUrl,
            job.ContainerReadyAtUtc,
            job.LastErrorRedacted,
            PublishingStoreSupport.ToVersion(job.RowVersion));
    }

    public static PublishAttemptRecord ToRecord(StoredPublishAttempt attempt, PublishingPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        return new PublishAttemptRecord(
            attempt.Id,
            attempt.JobId,
            platform,
            attempt.Destination,
            attempt.AttemptNumber,
            attempt.FencingToken,
            attempt.StartedAtUtc,
            attempt.PublishCallStartedAtUtc,
            attempt.OutcomeRecordedAtUtc,
            attempt.CompletedAtUtc,
            attempt.Outcome,
            attempt.RemoteContainerId,
            attempt.RemotePostId);
    }

    public static PreparedImageRecord ToRecord(StoredPreparedImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return new PreparedImageRecord(
            image.Id,
            image.Sha256,
            image.MimeType,
            image.SizeBytes,
            image.Width,
            image.Height,
            image.SourcePhotoId,
            image.CreatedAtUtc,
            image.PurgedAtUtc);
    }

    public static PublishEvidenceRecord ToRecord(StoredPublishEvidence evidence, PublishingPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        return new PublishEvidenceRecord(
            evidence.ApprovalId,
            platform,
            evidence.ImageSha256,
            evidence.ImageWidth,
            evidence.ImageHeight,
            evidence.ImageSizeBytes,
            evidence.ImageMimeType,
            evidence.ApprovedContentHash,
            evidence.RemotePublicationId,
            evidence.PublishedAtUtc);
    }

    public static DeliveryLinkRecord ToRecord(StoredDeliveryLink link, bool imagePurged)
    {
        ArgumentNullException.ThrowIfNull(link);
        return new DeliveryLinkRecord(
            link.Id,
            link.PreparedImageId,
            link.ApprovalId,
            link.IssuedAtUtc,
            link.RevokedAtUtc,
            link.ServeCount,
            new DeliveryLink(link.ExpiresAtUtc, link.RevokedAtUtc.HasValue, imagePurged));
    }

    public static PublishAuditEntry ToRecord(StoredPublishAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new PublishAuditEntry(
            entry.Id,
            entry.OccurredAtUtc,
            entry.ActorType,
            entry.ActorId,
            entry.EventType,
            entry.ApprovalId,
            entry.JobId,
            entry.DetailRedacted,
            entry.OwnerAuthorizationRef);
    }

    public static StoredPublishAuditEntry ToRow(PublishAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new StoredPublishAuditEntry
        {
            Id = entry.EntryId,
            CreatedAtUtc = entry.OccurredAtUtc,
            UpdatedAtUtc = entry.OccurredAtUtc,
            OccurredAtUtc = entry.OccurredAtUtc,
            ActorType = entry.ActorType,
            ActorId = entry.ActorId,
            EventType = entry.EventType,
            ApprovalId = entry.ApprovalId,
            JobId = entry.JobId,
            DetailRedacted = entry.DetailRedacted,
            OwnerAuthorizationRef = entry.OwnerAuthorizationReference,
        };
    }

    public static StoredPublishApproval ToRow(NewApproval request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ApprovalContent content = request.Snapshot.Content;
        return new StoredPublishApproval
        {
            Id = request.ApprovalId,
            CreatedAtUtc = request.CreatedAtUtc,
            UpdatedAtUtc = request.CreatedAtUtc,
            DraftId = request.DraftId,
            Platform = content.Platform,
            State = ApprovalState.Pending,
            Caption = content.Caption,
            PreparedImageId = content.PreparedImage.Id,
            PreparedImageSha256 = content.PreparedImage.Sha256,
            PlannedAtUtc = content.PlannedAtUtc,
            PlannedLocalDateTime = request.Schedule.PlannedLocalDateTime,
            SchedulingZoneId = request.Schedule.SchedulingZoneId,
            FallbackOccurrence = request.Schedule.FallbackOccurrence,
            PostIntent = content.PostIntent,
            ImageRemediationKind = content.Remediation.Kind,
            ImageRemediationParameters = content.Remediation.Parameters,
            ImageConfirmedAtUtc = content.Remediation.ConfirmedAtUtc,
            SourceType = content.SourceType,
            SourceId = content.SourceId,
            AcknowledgedWarningCodes = string.Join(ListSeparator, content.AcknowledgedWarningCodes.Select(code => code.ToString())),
            ContentHash = request.Snapshot.ContentHash,
            InvalidationFingerprint = InvalidationFingerprintJson.Serialize(request.Snapshot.Fingerprint),
            InvalidatedTrigger = null,
            CreatedBy = request.CreatedBy,
            ApprovedAtUtc = null,
            StateChangedAtUtc = request.CreatedAtUtc,
        };
    }

    public static ApprovalRecord ToRecord(StoredPublishApproval row, Guid? jobId)
    {
        ArgumentNullException.ThrowIfNull(row);
        IEnumerable<SocialWarningCode> warnings = row.AcknowledgedWarningCodes.Length == 0
            ? []
            : row.AcknowledgedWarningCodes.Split(ListSeparator).Select(name => Enum.Parse<SocialWarningCode>(name));
        var content = new ApprovalContent(
            row.Platform,
            row.Caption,
            new PreparedImageRef(row.PreparedImageId, row.PreparedImageSha256),
            row.PlannedAtUtc,
            row.SourceType,
            row.SourceId,
            row.PostIntent,
            warnings,
            new ImageRemediation(row.ImageRemediationKind, row.ImageRemediationParameters, row.ImageConfirmedAtUtc));
        ApprovalSnapshot snapshot = ApprovalSnapshot.Create(content, row.ApprovedAtUtc ?? row.CreatedAtUtc, InvalidationFingerprintJson.Deserialize(row.InvalidationFingerprint));
        if (!string.Equals(snapshot.ContentHash, row.ContentHash, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"The stored content hash of approval {row.Id} does not match its stored content."));
        }

        return new ApprovalRecord(
            row.Id,
            row.DraftId,
            row.Platform,
            row.State,
            snapshot,
            new ApprovalScheduleMetadata(row.PlannedLocalDateTime, row.SchedulingZoneId, row.FallbackOccurrence),
            row.CreatedBy,
            row.CreatedAtUtc,
            row.StateChangedAtUtc,
            row.InvalidatedTrigger,
            jobId,
            PublishingStoreSupport.ToVersion(row.RowVersion));
    }
}
