namespace PenguinPlank.Application.Catalog.Persistence;

/// <summary>
/// The existing-state fact an update-piece use case needs about a piece before it may edit it.
/// </summary>
/// <remarks>An immutable value with no I/O (coding-standards §1).</remarks>
public sealed record PieceEditFacts
{
    /// <summary>Whether the piece is active; an archived piece rejects new transactions (requirement 1.8).</summary>
    public required bool IsActive { get; init; }
}
