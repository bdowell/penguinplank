using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Costing;

/// <summary>A group of equal-width strips of one wood in a lumber recipe.</summary>
public class LumberRecipeStrip : Entity
{
    /// <summary>The owning recipe.</summary>
    public Guid LumberRecipeId { get; set; }

    /// <summary>The catalog wood species used by this strip group.</summary>
    public Guid WoodSpeciesId { get; set; }

    /// <summary>The number of strips in one finished product.</summary>
    public int Count { get; set; }

    /// <summary>The finished width of each strip in inches.</summary>
    public decimal WidthInches { get; set; }

    /// <summary>The optional default price per board foot in USD; null means not yet priced.</summary>
    public decimal? PricePerBoardFoot { get; set; }
}
