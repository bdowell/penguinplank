namespace PenguinPlank.Web.Operations;

/// <summary>A wood species name from the lookup.</summary>
/// <param name="Id">The species identifier.</param>
/// <param name="Name">The display name.</param>
/// <param name="IsArchived">Whether the species is archived.</param>
public sealed record WoodSpeciesName(Guid Id, string Name, bool IsArchived);
