namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The lifecycle state of a stored catalog import preview.</summary>
/// <remarks>
/// Persisted as text. <see cref="Applying"/> is only visible inside the apply transaction or after
/// a crash; the retention purge treats an <see cref="Applying"/> preview past its expiry as expired.
/// </remarks>
public enum ImportPreviewStatus
{
    /// <summary>The preview is stored and can be reviewed, changed, and applied until it expires.</summary>
    Active = 0,

    /// <summary>An apply has claimed the preview inside its transaction.</summary>
    Applying = 1,

    /// <summary>The preview was applied once; its blobs are deleted.</summary>
    Applied = 2,

    /// <summary>The preview passed its retention period; its blobs are deleted and the header is kept.</summary>
    Expired = 3,
}
