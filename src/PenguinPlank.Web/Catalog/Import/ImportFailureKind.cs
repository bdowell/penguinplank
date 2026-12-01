namespace PenguinPlank.Web.Catalog.Import;

/// <summary>The kind of import failure the page explains to the Owner.</summary>
public enum ImportFailureKind
{
    /// <summary>The file was unreadable or malformed.</summary>
    FileRejected,

    /// <summary>The preview expired or no longer exists.</summary>
    PreviewExpired,

    /// <summary>The catalog changed after the preview was created.</summary>
    StalePreview,

    /// <summary>The apply was rolled back because rows failed.</summary>
    ApplyRejected,

    /// <summary>The preview was already applied by an earlier run.</summary>
    AlreadyApplied,

    /// <summary>Any other failure.</summary>
    Other,
}
