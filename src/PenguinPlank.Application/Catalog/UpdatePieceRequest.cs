namespace PenguinPlank.Application.Catalog;

/// <summary>
/// The inputs required to update an existing <c>ProductPiece</c>, including the concurrency token
/// the edit must match.
/// </summary>
/// <remarks>
/// A piece is a mutable aggregate protected by optimistic concurrency: an edit presents the
/// <see cref="ExpectedVersion"/> opaque token and is rejected if stale rather than silently
/// overwriting newer state (requirements 6.5, 6.6). Each editable member replaces the stored value.
/// The piece code, production date, and care-profile version are absent because they are not
/// changed by a general field update. This is an immutable request value with no I/O
/// (coding-standards §1, §5).
/// </remarks>
public sealed record UpdatePieceRequest
{
    /// <summary>The identifier of the piece to update. Required.</summary>
    public required Guid PieceId { get; init; }

    /// <summary>The opaque concurrency token the caller read with the piece (the encoded ETag/If-Match value).</summary>
    public required string ExpectedVersion { get; init; }

    /// <summary>The piece's optional actual sizing with its explicit unit (requirements 1.3, 1.4).</summary>
    public Dimensions? Dimensions { get; init; }

    /// <summary>The piece's optional actual finish.</summary>
    public string? Finish { get; init; }

    /// <summary>The optional public-safe maker's story.</summary>
    public string? Story { get; init; }

    /// <summary>The optional free-form operational status label.</summary>
    public string? Status { get; init; }
}
