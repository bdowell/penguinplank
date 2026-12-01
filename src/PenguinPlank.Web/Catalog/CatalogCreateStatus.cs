namespace PenguinPlank.Web.Catalog;

/// <summary>The lifecycle of a single catalog create as the user sees it.</summary>
public enum CatalogCreateStatus
{
    /// <summary>The form holds values that have not been submitted, or the last submit was not attempted.</summary>
    Editing,

    /// <summary>A create is in flight; further submits are ignored.</summary>
    Saving,

    /// <summary>The server confirmed the create.</summary>
    Created,

    /// <summary>
    /// The server could not be reached or failed, so the outcome is unknown. The record is not
    /// queued; the user may resubmit it explicitly.
    /// </summary>
    Unsaved,

    /// <summary>The server answered but did not accept the values (validation, duplicate, permission).</summary>
    Rejected,
}
