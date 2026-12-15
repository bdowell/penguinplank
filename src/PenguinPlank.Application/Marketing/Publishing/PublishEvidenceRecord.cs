using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The stored publishing evidence of an approval. It is created with the approval and completed once, at publication.
/// It holds copied image facts and has no reference to the prepared image record, so a purge cannot change it. Container
/// and post identifiers are not duplicated here; they stay on the attempt records.
/// </summary>
/// <param name="ApprovalId">The approval the evidence belongs to.</param>
/// <param name="Platform">The platform.</param>
/// <param name="ImageSha256">The image SHA-256.</param>
/// <param name="ImageWidth">The image width in pixels.</param>
/// <param name="ImageHeight">The image height in pixels.</param>
/// <param name="ImageSizeBytes">The image size in bytes.</param>
/// <param name="MimeType">The image MIME type.</param>
/// <param name="ApprovedContentHash">The hash of the approved content.</param>
/// <param name="RemotePublicationId">The platform's publication id, or <see langword="null"/> until published.</param>
/// <param name="PublishedAtUtc">When the post was published, or <see langword="null"/> until published.</param>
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
    /// <summary>Gets a value indicating whether the publication facts are recorded.</summary>
    public bool IsComplete => RemotePublicationId is not null && PublishedAtUtc.HasValue;

    /// <summary>Converts a complete record to the Domain evidence value.</summary>
    /// <returns>The evidence, or <see langword="null"/> while the publication facts are not recorded.</returns>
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
