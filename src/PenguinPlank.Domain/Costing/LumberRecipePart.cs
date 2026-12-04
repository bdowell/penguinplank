using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Costing;

/// <summary>One separately milled piece of a finished product, for example a base or a cutting top.</summary>
/// <remarks>Dimensions are finished measurements in inches, independent of the catalog dimensions.</remarks>
public class LumberRecipePart : Entity
{
    /// <summary>The owning recipe.</summary>
    public Guid LumberRecipeId { get; set; }

    /// <summary>The part name, unique within its recipe.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The position of the part within the recipe, starting at zero.</summary>
    public int SortOrder { get; set; }

    /// <summary>The number of identical pieces of this part in one finished product.</summary>
    public int Quantity { get; set; } = 1;

    /// <summary>The construction orientation of this part.</summary>
    public LumberGrain Grain { get; set; }

    /// <summary>Finished length in inches.</summary>
    public decimal LengthInches { get; set; }

    /// <summary>Finished width in inches.</summary>
    public decimal WidthInches { get; set; }

    /// <summary>Finished thickness in inches.</summary>
    public decimal ThicknessInches { get; set; }

    /// <summary>Additional purchasing allowance as a percentage of finished volume.</summary>
    public decimal WastePercent { get; set; }
}
