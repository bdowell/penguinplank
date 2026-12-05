namespace PenguinPlank.Web.Fulfillment;

/// <summary>A variant added to planning by hand, from the Recipes tab.</summary>
public sealed class ManualPlanItem
{
    /// <summary>Creates a manual item with a quantity of one.</summary>
    /// <param name="variantId">The variant.</param>
    /// <param name="label">The catalog name shown to the user.</param>
    public ManualPlanItem(Guid variantId, string label)
    {
        VariantId = variantId;
        Label = label;
    }

    /// <summary>Gets the variant.</summary>
    public Guid VariantId { get; }

    /// <summary>Gets the catalog name.</summary>
    public string Label { get; }

    /// <summary>Gets or sets the units wanted.</summary>
    public int Quantity { get; set; } = 1;
}
