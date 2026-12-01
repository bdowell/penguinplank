namespace PenguinPlank.Web.Catalog.Import;

/// <summary>The states of the import page (requirements 17.9 to 17.13).</summary>
public enum ImportPageStatus
{
    /// <summary>No preview exists. The Owner chooses a file.</summary>
    Idle,

    /// <summary>A file is being uploaded and planned.</summary>
    Uploading,

    /// <summary>A preview is shown and its decisions can change.</summary>
    Reviewing,

    /// <summary>The Owner is asked to confirm the apply. Nothing has been sent.</summary>
    Confirming,

    /// <summary>The apply request is in progress.</summary>
    Applying,

    /// <summary>The apply succeeded and the run is shown.</summary>
    Applied,

    /// <summary>The connection was lost, so the result of the apply is not known.</summary>
    ApplyUnknown,

    /// <summary>The server refused or rolled back the apply.</summary>
    ApplyRejected,
}
