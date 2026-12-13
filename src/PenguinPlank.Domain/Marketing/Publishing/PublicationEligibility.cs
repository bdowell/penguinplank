namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Whether a post may be published at a given instant.</summary>
public enum PublicationEligibility
{
    /// <summary>The planned instant has not been reached.</summary>
    NotYetDue = 0,

    /// <summary>The planned instant has been reached; the post may be published.</summary>
    Eligible = 1,
}
