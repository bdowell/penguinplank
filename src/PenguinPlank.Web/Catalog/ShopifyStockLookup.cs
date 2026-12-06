using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Catalog;

/// <summary>Reads the Shopify count of the variants on a page, asking the server in batches under its limit.</summary>
public static class ShopifyStockLookup
{
    /// <summary>The number of variants asked about in one request, kept under the server limit and the URL length limit.</summary>
    public const int BatchSize = 50;

    /// <summary>Looks up the Shopify count of each variant.</summary>
    /// <param name="client">The fulfillment API client.</param>
    /// <param name="variantIds">The variants to read.</param>
    /// <param name="cancellationToken">A token to cancel the lookup.</param>
    /// <returns>The count of each variant, or <see langword="null"/> when any request failed.</returns>
    public static async Task<IReadOnlyDictionary<Guid, FulfillmentStockItemResponse>?> FindAsync(
        IFulfillmentApiClient client, IEnumerable<Guid> variantIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(variantIds);
        var found = new Dictionary<Guid, FulfillmentStockItemResponse>();
        foreach (Guid[] batch in variantIds.Distinct().Chunk(BatchSize))
        {
            ApiResult<FulfillmentStockResponse> result = await client.GetStockAsync(batch, cancellationToken);
            if (result.Error is not null || result.Value is null)
            {
                return null;
            }

            foreach (FulfillmentStockItemResponse item in result.Value.Items)
            {
                found[item.VariantId] = item;
            }
        }

        return found;
    }
}
