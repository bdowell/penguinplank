namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The outcome of a purge attempt.</summary>
public enum PurgeOutcome
{
    /// <summary>The bytes are gone and the record is marked purged.</summary>
    Purged = 0,

    /// <summary>The policy result no longer allows a purge (or never did). Nothing changed and no bytes were deleted.</summary>
    Retained = 1,

    /// <summary>The image record does not exist.</summary>
    NotFound = 2,

    /// <summary>The byte delete failed. The record stays unpurged for a later retry.</summary>
    DeleteFailed = 3,
}
