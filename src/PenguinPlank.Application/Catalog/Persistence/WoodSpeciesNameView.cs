namespace PenguinPlank.Application.Catalog.Persistence;

/// <summary>A wood species identifier and name, without any cost data.</summary>
/// <param name="Id">The wood species identifier.</param>
/// <param name="Name">The wood species name.</param>
/// <param name="IsArchived">Whether the species is archived.</param>
public sealed record WoodSpeciesNameView(Guid Id, string Name, bool IsArchived);
