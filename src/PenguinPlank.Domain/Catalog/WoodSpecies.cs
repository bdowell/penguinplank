using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Catalog;

/// <summary>
/// A configurable reference record for a species of wood (for example, walnut, maple,
/// cherry) used in product composition.
/// </summary>
/// <remarks>
/// Wood species is seedable reference master data referenced by <see cref="VariantWood"/> and
/// <see cref="PieceWood"/> composition links. It derives from <see cref="VersionedEntity"/> so that Owner edits of its name, price and
/// active flag are protected by ETag concurrency. An archived (inactive) species remains
/// referenced by existing compositions but is not offered for new ones.
/// </remarks>
public class WoodSpecies : VersionedEntity
{
    /// <summary>The species name (for example, "Walnut"). Required.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Whether the species is active and available for new compositions.</summary>
    public bool ActiveFlag { get; set; } = true;

    /// <summary>
    /// The Owner's current purchase price per board foot in USD. Null for species that have not been priced yet
    /// (for example, species created implicitly from a recipe before the wood-type list existed).
    /// </summary>
    public decimal? PricePerBoardFoot { get; set; }
}
