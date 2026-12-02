namespace PenguinPlank.Web.Api;

/// <summary>
/// Tracks whether the last save was rejected because the record changed (HTTP 412, requirement 16.8).
/// While set, the page shows a reload prompt. The state never alters the user's entries and never
/// resubmits the edit, so newer server state is not overwritten.
/// </summary>
public sealed class StaleEditState
{
    /// <summary>Gets a value indicating whether the last save hit a stale version.</summary>
    public bool IsStale { get; private set; }

    /// <summary>Records the outcome of a save.</summary>
    /// <param name="error">The failure, or <see langword="null"/> after a success.</param>
    /// <returns><see langword="true"/> when the failure was a stale version.</returns>
    public bool Record(ApiError? error)
    {
        IsStale = error is { IsStaleVersion: true };
        return IsStale;
    }

    /// <summary>Clears the stale flag, for example after the user reloads or edits again.</summary>
    public void Clear() => IsStale = false;
}
