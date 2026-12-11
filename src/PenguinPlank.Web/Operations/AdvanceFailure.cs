namespace PenguinPlank.Web.Operations;

/// <summary>Why an advance did not succeed.</summary>
public enum AdvanceFailure
{
    /// <summary>The advance succeeded.</summary>
    None,

    /// <summary>The line changed since it was loaded.</summary>
    Stale,

    /// <summary>The server or the request rejected the advance.</summary>
    Rejected,

    /// <summary>The server could not be reached, so the advance is not confirmed.</summary>
    Connectivity,
}
