using PenguinPlank.Domain.Common;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>Persistence row of the publish evidence of an approval (table <c>PublishEvidence</c>). It has no foreign key to the prepared image.</summary>
internal sealed class StoredPublishEvidence : Entity
{
    public Guid ApprovalId { get; set; }
    public string ImageSha256 { get; set; } = string.Empty;
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public long ImageSizeBytes { get; set; }
    public string ImageMimeType { get; set; } = string.Empty;
    public string ApprovedContentHash { get; set; } = string.Empty;
    public string? RemotePublicationId { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }
}
