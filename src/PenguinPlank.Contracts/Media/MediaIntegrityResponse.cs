namespace PenguinPlank.Contracts.Media;

/// <summary>
/// The versioned transport shape of the Owner-only media integrity report (requirement 8.7 / A6):
/// metadata whose backing file is missing and stored files that no metadata references.
/// </summary>
/// <remarks>
/// The report identifies files by their opaque storage key only. It carries no filesystem path, root
/// directory, or configuration value. The lists are ordered ordinally and the counts always equal the
/// list lengths. The report is read-only; nothing is deleted or repaired.
/// </remarks>
public sealed record MediaIntegrityResponse
{
    /// <summary>Gets a value indicating whether neither a missing file nor an orphan was found.</summary>
    public required bool IsClean { get; init; }

    /// <summary>Gets the number of metadata records whose backing file is missing.</summary>
    public required int MissingFileCount { get; init; }

    /// <summary>Gets the number of stored files that no metadata references.</summary>
    public required int OrphanFileCount { get; init; }

    /// <summary>Gets the storage keys referenced by metadata for which no stored file exists.</summary>
    public required IReadOnlyList<string> MissingFileKeys { get; init; }

    /// <summary>Gets the storage keys of stored files that no metadata references.</summary>
    public required IReadOnlyList<string> OrphanFileKeys { get; init; }
}
