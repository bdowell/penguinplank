namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// The record counts an apply would produce under the current plan and decisions, shown in the apply
/// confirmation (catalog-csv-import requirement 17.9).
/// </summary>
/// <param name="ProductsToCreate">Products that would be created.</param>
/// <param name="VariantsToCreate">Variants that would be created.</param>
/// <param name="ProductsToUpdate">Products whose fields would change.</param>
/// <param name="VariantsToUpdate">Variants whose fields would change.</param>
/// <param name="MappingsToCreate">Product and variant mappings that would be created.</param>
public sealed record ImportApplyForecast(
    int ProductsToCreate,
    int VariantsToCreate,
    int ProductsToUpdate,
    int VariantsToUpdate,
    int MappingsToCreate)
{
    /// <summary>
    /// Counts what apply would do, following the same row actions as the apply use case: a selected Create
    /// row creates a variant (and its product when the product is new); a selected Update row updates the
    /// product and variant fields that differ; a row with an accepted SKU suggestion gets a variant mapping,
    /// whether it is selected for update or only mapped; and each product that has at least one acted-on
    /// row and no mapping gets one.
    /// </summary>
    /// <param name="plan">The current plan.</param>
    /// <param name="decisions">The current decisions.</param>
    /// <returns>The forecast.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static ImportApplyForecast Calculate(ImportPlan plan, ImportDecisions decisions)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(decisions);

        IReadOnlySet<int> selected = ImportSelection.Resolve(plan, decisions);
        HashSet<string> productsToCreate = new(StringComparer.Ordinal);
        HashSet<string> productsToMap = new(StringComparer.Ordinal);
        int variantsToCreate = 0;
        int productsToUpdate = 0;
        int variantsToUpdate = 0;
        int variantMappings = 0;

        foreach (ImportPlanRow row in plan.Rows)
        {
            bool isSelected = selected.Contains(row.RecordNumber);
            bool isMapOnly = row.Outcome is ImportRowOutcome.Update or ImportRowOutcome.Unchanged
                && row.Suggestion is not null
                && decisions.AcceptedSuggestions.Contains(row.RecordNumber);
            bool isCreate = row.Outcome == ImportRowOutcome.Create && isSelected;
            bool isUpdate = row.Outcome == ImportRowOutcome.Update && isSelected;

            if (!isCreate && !isUpdate && !isMapOnly)
            {
                continue;
            }

            if (isCreate)
            {
                variantsToCreate++;
                variantMappings++;
                if (row.ProductDisposition.Kind == ProductDispositionKind.CreateNew)
                {
                    productsToCreate.Add(row.ProductKey);
                }
            }

            if (isUpdate)
            {
                productsToUpdate += row.ProductDiffs.Count > 0 ? 1 : 0;
                variantsToUpdate += row.VariantDiffs.Count > 0 ? 1 : 0;
            }

            if (isMapOnly)
            {
                variantMappings++;
            }

            if (row.ProductDisposition.Kind == ProductDispositionKind.CreateNew || row.NeedsProductMapping)
            {
                productsToMap.Add(row.ProductKey);
            }
        }

        return new ImportApplyForecast(
            productsToCreate.Count,
            variantsToCreate,
            productsToUpdate,
            variantsToUpdate,
            productsToMap.Count + variantMappings);
    }
}
