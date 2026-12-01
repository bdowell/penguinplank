namespace PenguinPlank.Contracts.Catalog;

/// <summary>
/// The versioned request body for editing a <c>ProductPiece</c> via
/// <c>PATCH /api/v1/pieces/{id}</c>.
/// </summary>
/// <remarks>
/// A standalone Contracts DTO carrying intent only (dependency rule; coding-standards §3). The
/// concurrency token travels in the HTTP <c>If-Match</c> header, not this body, so a stale edit is
/// rejected (requirements 6.5, 6.6). Every member replaces the stored value, so an omitted member
/// clears it. The piece code, owning variant, production date, and care-profile version are
/// deliberately absent: the code is the piece's business identity, and the production date decides
/// which care version the piece preserves (requirement 2.4), so neither changes through a general
/// field update. Publication state changes only through the explicit publish and withdraw actions.
/// </remarks>
public sealed record UpdatePieceContract
{
    /// <summary>The piece's optional actual sizing with its explicit unit.</summary>
    public DimensionsContract? Dimensions { get; init; }

    /// <summary>The piece's optional actual finish.</summary>
    public string? Finish { get; init; }

    /// <summary>The optional public-safe maker's story for this individual piece.</summary>
    public string? Story { get; init; }

    /// <summary>The optional free-form operational status label.</summary>
    public string? Status { get; init; }
}
