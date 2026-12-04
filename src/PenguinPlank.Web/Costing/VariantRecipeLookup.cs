using PenguinPlank.Contracts.Costing;
using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Costing;

/// <summary>Finds which variants on a page already have a lumber recipe, asking the server in small batches.</summary>
public static class VariantRecipeLookup
{
    /// <summary>The number of variants asked about in one request, kept under the server limit and the URL length limit.</summary>
    public const int BatchSize = 50;

    /// <summary>Looks up the variants that have a saved recipe.</summary>
    /// <param name="client">The costing API client.</param>
    /// <param name="variantIds">The variants to check.</param>
    /// <param name="cancellationToken">A token to cancel the lookup.</param>
    /// <returns>The variants with a recipe, or null when any request failed so the caller shows no recipe actions.</returns>
    public static async Task<IReadOnlySet<Guid>?> FindAsync(
        ICostingApiClient client, IEnumerable<Guid> variantIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(variantIds);
        var found = new HashSet<Guid>();
        foreach (Guid[] batch in variantIds.Distinct().Chunk(BatchSize))
        {
            ApiResult<LumberRecipeVariantsResponse> result = await client.ListVariantsWithRecipesAsync(batch, cancellationToken);
            if (result.Error is not null || result.Value is null)
            {
                return null;
            }

            found.UnionWith(result.Value.VariantIds);
        }

        return found;
    }
}
