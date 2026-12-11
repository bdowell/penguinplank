namespace PenguinPlank.Contracts.Catalog;

/// <summary>
/// The versioned transport shape for one wood species name in the catalog lookup list. It carries
/// no cost fields, so staff may read it.
/// </summary>
/// <remarks>A standalone Contracts DTO with no server dependency (coding-standards §3).</remarks>
public sealed record WoodSpeciesNameResponse
{
    /// <summary>The wood species identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>The wood species name.</summary>
    public required string Name { get; init; }

    /// <summary>Whether the species is archived (no longer active for new compositions).</summary>
    public required bool IsArchived { get; init; }
}
