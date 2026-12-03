using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Costing;

/// <summary>A reusable lumber estimate recipe for one catalog variant.</summary>
/// <remarks>
/// Dimensions are finished measurements in inches, independent of the catalog dimensions.
/// The recipe is an estimate based on finished volume and waste, not a cut plan.
/// All recipe and strip edits must advance this aggregate's row version.
/// </remarks>
public class LumberRecipe : VersionedEntity
{
    /// <summary>The catalog variant to which this recipe belongs.</summary>
    public Guid VariantId { get; set; }

    /// <summary>The construction orientation.</summary>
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
