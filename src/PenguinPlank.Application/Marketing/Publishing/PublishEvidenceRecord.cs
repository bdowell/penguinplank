using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The stored publishing evidence of an approval. It is created with the approval and its publication pair is filled at
/// most once, when the job is completed with a remote publication id and time. It holds copied image facts and has no
/// reference to the prepared image record, so a purge cannot change it. Container and post identifiers are not duplicated
/// here; they stay on the attempt records.
/// </summary>
/// <remarks>
/// The publication pair (<see cref="RemotePublicationId"/>, <see cref="PublishedAtUtc"/>) is NOT a published flag. It is
/// NULL for a job that is Published through a URL-only Owner resolution (the Owner confirmed the post by URL and
/// supplied no remote id and publication time), and it is NULL for every job that is not yet published. Decide whether
/// a post is published from the job status (<c>PublishJobRecord.Status</c>), never from this record.
/// </remarks>
/// <param name="ApprovalId">The approval the evidence belongs to.</param>
/// <param name="Platform">The platform.</param>
/// <param name="ImageSha256">The image SHA-256.</param>
/// <param name="ImageWidth">The image width in pixels.</param>
/// <param name="ImageHeight">The image height in pixels.</param>
/// <param name="ImageSizeBytes">The image size in bytes.</param>
/// <param name="MimeType">The image MIME type.</param>
/// <param name="ApprovedContentHash">The hash of the approved content.</param>
/// <param name="RemotePublicationId">The platform's publication id, or <see langword="null"/> when none was recorded (not yet published, or a URL-only Owner resolution).</param>
/// <param name="PublishedAtUtc">When the platform published the post, or <see langword="null"/> when none was recorded (not yet published, or a URL-only Owner resolution).</param>
public sealed record PublishEvidenceRecord(
    Guid ApprovalId,
    PublishingPlatform Platform,
    string ImageSha256,
    int ImageWidth,
    int ImageHeight,
    long ImageSizeBytes,
    string MimeType,
    string ApprovedContentHash,
    string? RemotePublicationId,
    DateTimeOffset? PublishedAtUtc)
{
    /// <summary>
    /// Gets a value indicating whether the publication pair is recorded. A <see langword="false"/> value does NOT mean the
    /// post is unpublished: a URL-only Owner resolution is Published with no pair. Use the job status for that decision.
    /// </summary>
    public bool HasPublicationFacts => RemotePublicationId is not null && PublishedAtUtc.HasValue;

    /// <summary>Converts the record to the Domain evidence value when the publication pair is recorded.</summary>
    /// <returns>The evidence, or <see langword="null"/> when no pair is recorded (this says nothing about whether the job is published).</returns>
    public PublishEvidence? ToDomainEvidence() =>
        RemotePublicationId is { } publicationId && PublishedAtUtc is { } publishedAt
            ? new PublishEvidence(
                ApprovalId,
                Platform,
                publicationId,
                ImageSha256,
                ImageWidth,
                ImageHeight,
                ImageSizeBytes,
                MimeType,
                ApprovedContentHash,
                publishedAt)
            : null;
}
