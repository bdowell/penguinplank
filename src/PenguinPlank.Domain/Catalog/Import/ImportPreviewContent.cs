namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// The bulky part of a stored catalog import preview: the retained-column records and the
/// computed plan, each as a compressed blob. One row per <see cref="ImportPreview"/>.
/// </summary>
/// <remarks>
/// The row is deleted when the preview expires or is applied, while the header is kept
/// (requirements 7.14 and 7.16). The records blob holds only retained columns, so Cost per item
/// and every other discarded column are never stored. The key is the preview identifier, so
/// this type does not derive from <see cref="Common.Entity"/>.
/// </remarks>
public class ImportPreviewContent
{
    /// <summary>The owning preview; also the primary key.</summary>
    public Guid PreviewId { get; set; }

#pragma warning disable CA1819 // Properties should not return arrays: the blobs are opaque varbinary values mapped by EF.

    /// <summary>The compressed serialized retained records.</summary>
    public byte[] RecordsBlob { get; set; } = [];

    /// <summary>The compressed serialized import plan.</summary>
    public byte[] PlanBlob { get; set; } = [];

#pragma warning restore CA1819

    /// <summary>The blob format version, so a later reader can reject or migrate old blobs.</summary>
    public int FormatVersion { get; set; }
}
