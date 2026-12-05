namespace PenguinPlank.Web.Fulfillment;

/// <summary>A variant that needs lumber and the number to make.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="Label">The catalog name.</param>
/// <param name="Quantity">The units to make.</param>
public sealed record MakeItem(Guid VariantId, string Label, int Quantity);

/// <summary>Splits the confirmed Make quantities into those with a recipe and those without.</summary>
/// <param name="Estimable">The items to send to the lumber estimate.</param>
/// <param name="MissingRecipe">The items that need a recipe before their lumber can be estimated.</param>
public sealed record LumberScope(IReadOnlyList<MakeItem> Estimable, IReadOnlyList<MakeItem> MissingRecipe)
{
    /// <summary>Gets a value indicating whether a shortage cannot be estimated, so lumber totals are incomplete.</summary>
    public bool IsIncomplete => MissingRecipe.Count > 0;

    /// <summary>Gets a value indicating whether anything needs to be made.</summary>
    public bool HasMake => Estimable.Count > 0 || MissingRecipe.Count > 0;

    /// <summary>
    /// Takes only confirmed Make quantities, never the units still waiting on stock or a match, and separates the variants
    /// with no saved recipe.
    /// </summary>
    /// <param name="plan">The reconciled plan.</param>
    /// <param name="variantsWithRecipe">The variants that have a saved lumber recipe.</param>
    /// <returns>The estimable and missing-recipe items.</returns>
    public static LumberScope From(FulfillmentPlan plan, IReadOnlySet<Guid> variantsWithRecipe)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(variantsWithRecipe);
        List<MakeItem> items = [.. plan.Rows.Where(row => row.Make > 0).Select(row => new MakeItem(row.VariantId, row.Label, row.Make!.Value))];
        return new LumberScope(
            [.. items.Where(item => variantsWithRecipe.Contains(item.VariantId))],
            [.. items.Where(item => !variantsWithRecipe.Contains(item.VariantId))]);
    }
}
