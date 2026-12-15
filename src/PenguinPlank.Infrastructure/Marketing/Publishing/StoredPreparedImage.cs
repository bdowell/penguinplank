using PenguinPlank.Domain.Common;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>Persistence row of a prepared publish image (table <c>PreparedImages</c>). Immutable except <see cref="PurgedAtUtc"/>, which is set once.</summary>
internal sealed class StoredPreparedImage : Entity
{
    public string StorageKey { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public Guid SourcePhotoId { get; set; }
    public DateTimeOffset? PurgedAtUtc { get; set; }
}
