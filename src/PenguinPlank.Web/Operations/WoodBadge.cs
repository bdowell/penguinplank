namespace PenguinPlank.Web.Operations;

/// <summary>One wood badge to display.</summary>
/// <param name="SpeciesId">The species identifier.</param>
/// <param name="Name">The species display name.</param>
/// <param name="Tint">The color family.</param>
public sealed record WoodBadge(Guid SpeciesId, string Name, WoodTintKey Tint);
