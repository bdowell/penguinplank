namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The recorded outcome of one publish attempt. Stored as the member name; the numeric values are pinned. An outcome
/// that means the platform may have accepted the call is never grouped with a known failure.
/// </summary>
public enum AttemptOutcome
{
    /// <summary>No outcome has been recorded yet.</summary>
    Pending = 0,

    /// <summary>The platform confirmed the call and returned a remote id.</summary>
    Succeeded = 1,

    /// <summary>A confirmed transient failure: the platform definitely did not accept the call and returned no remote id (for example a container creation failure or a failure before the request was sent).</summary>
    TransientFailure = 2,

    /// <summary>The platform rate-limited the request without accepting it.</summary>
    RateLimited = 3,

    /// <summary>The platform permanently rejected the content itself.</summary>
    PlatformRejected = 4,

    /// <summary>The request timed out after it was sent, so the platform may have accepted it.</summary>
    TimeoutAfterSend = 5,

    /// <summary>The connection was lost after the request was sent, so the platform may have accepted it.</summary>
    ConnectionLostAfterSend = 6,

    /// <summary>Any other result where the platform may have accepted the call.</summary>
    OutcomeUnknown = 7,

    /// <summary>The platform rejected the token. Retrying cannot help until the connection is renewed.</summary>
    InvalidToken = 8,
}
