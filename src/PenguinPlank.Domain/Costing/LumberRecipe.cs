using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Costing;

/// <summary>A reusable lumber estimate recipe for one catalog variant, made up of one or more parts.</summary>
/// <remarks>
/// The dimensions, grain, waste and wood groups live on the <see cref="LumberRecipePart"/> records. The
/// recipe is an estimate based on finished volume and waste, not a cut plan. All recipe, part and strip
/// edits must advance this aggregate's row version.
/// </remarks>
public class LumberRecipe : VersionedEntity
{
    /// <summary>The catalog variant to which this recipe belongs.</summary>
    public Guid VariantId { get; set; }
}
