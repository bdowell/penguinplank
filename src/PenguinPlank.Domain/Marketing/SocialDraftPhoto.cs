using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Marketing;

/// <summary>
/// A photo chosen for a <see cref="SocialDraft"/>: either a library photo (a reference to a
/// <c>MediaAsset</c>) or an upload held in the private social photo store.
/// </summary>
/// <remarks>
/// Exactly one of <see cref="MediaAssetId"/> and <see cref="StorageKey"/> is set. Removing the row
/// never deletes a library <c>MediaAsset</c>. <see cref="SortOrder"/> is not unique so a reorder is one
/// transaction.
/// </remarks>
public class SocialDraftPhoto : Entity
{
    /// <summary>The owning draft.</summary>
    public Guid SocialDraftId { get; set; }

    /// <summary>The 0-based position within the draft.</summary>
    public int SortOrder { get; set; }

    /// <summary>The library <c>MediaAsset</c>, or <see langword="null"/> for an upload.</summary>
    public Guid? MediaAssetId { get; set; }

    /// <summary>The random private storage key of an upload, or <see langword="null"/> for a library photo.</summary>
    public string? StorageKey { get; set; }

    /// <summary>The validated image MIME type.</summary>
    public string MimeType { get; set; } = string.Empty;

    /// <summary>The size in bytes.</summary>
    public long SizeBytes { get; set; }

    /// <summary>The content checksum.</summary>
    public string Checksum { get; set; } = string.Empty;
}
