using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace PenguinPlank.Application.Marketing;

/// <summary>
/// Works out whether a variant can honestly be announced as in stock, from the last Shopify stock sync and the
/// workshop quantity not held by allocations. A failed read never throws: the answer becomes Unknown.
/// </summary>
public sealed class SocialAvailabilityService
{
    private const string ShopifyReadFailedReason = "Shopify stock could not be read.";
    private const string NoShopifyRecordReason = "Shopify has no stock record for this variant.";

    private readonly IFulfillmentStockReader _stock;
    private readonly IInventoryReader _inventory;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _freshnessLimit;

    /// <summary>Initializes the service.</summary>
    /// <param name="stock">Reads the Shopify stock snapshot.</param>
    /// <param name="inventory">Reads the workshop quantity not held by allocations.</param>
    /// <param name="clock">The time source.</param>
    /// <param name="options">The validated planner options.</param>
    public SocialAvailabilityService(
        IFulfillmentStockReader stock,
        IInventoryReader inventory,
        TimeProvider clock,
        SocialPlannerOptions options)
    {
        ArgumentNullException.ThrowIfNull(stock);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(options);
        Result validation = options.Validate();
        if (validation.IsFailure)
        {
            throw new ArgumentException(validation.Error.Message, nameof(options));
        }

        _stock = stock;
        _inventory = inventory;
        _clock = clock;
        _freshnessLimit = options.FreshnessLimit;
    }

    /// <summary>Evaluates one variant.</summary>
    /// <param name="variantId">The variant to evaluate.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The state and a one-sentence reason. Unknown when any read fails.</returns>
    public async Task<SocialAvailabilityResult> EvaluateAsync(Guid variantId, CancellationToken cancellationToken)
    {
        VariantFulfillmentStock? shopify;
        try
        {
            FulfillmentStockSnapshot snapshot = await _stock.ReadAsync([variantId], cancellationToken).ConfigureAwait(false);
            shopify = snapshot.Items.FirstOrDefault(item => item.VariantId == variantId);
        }
#pragma warning disable CA1031 // A failed stock read must degrade to Unknown instead of failing a draft (requirement 5; design Error Handling).
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return new SocialAvailabilityResult(AvailabilityState.Unknown, ShopifyReadFailedReason);
        }

        if (shopify is null)
        {
            return new SocialAvailabilityResult(AvailabilityState.Unknown, NoShopifyRecordReason);
        }

        if (shopify.AvailableQuantity is null)
        {
            // Shopify's quantity is unknown, so the workshop quantity cannot change the answer: skip that read.
            return SocialAvailabilityPolicy.Evaluate(
                shopifyAvailable: null,
                DescribeUnknown(shopify.UnknownReason),
                shopify.SyncedAtUtc,
                localUnallocated: null,
                _clock.GetUtcNow(),
                _freshnessLimit);
        }

        int? local = await ReadLocalAsync(variantId, cancellationToken).ConfigureAwait(false);
        return SocialAvailabilityPolicy.Evaluate(
            shopify.AvailableQuantity,
            shopifyUnknownReason: null,
            shopify.SyncedAtUtc,
            local,
            _clock.GetUtcNow(),
            _freshnessLimit);
    }

    private async Task<int?> ReadLocalAsync(Guid variantId, CancellationToken cancellationToken)
    {
        try
        {
            Result<int> local = await _inventory.GetAvailableQuantityAsync(variantId, cancellationToken).ConfigureAwait(false);
            return local.IsSuccess ? local.Value : null;
        }
#pragma warning disable CA1031 // A failed workshop quantity read must degrade to Unknown instead of failing a draft.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private static string? DescribeUnknown(StockUnknownReason reason)
    {
        return reason switch
        {
            StockUnknownReason.None => null,
            StockUnknownReason.WorkshopNotLinkedToShopify => "The workshop is not linked to a Shopify location.",
            StockUnknownReason.NoInventorySynced => "Shopify stock has not been synced.",
            StockUnknownReason.VariantNotLinked => "This variant is not linked to Shopify.",
            StockUnknownReason.SerializedTracking => "Serialized pieces are not counted by Shopify.",
            StockUnknownReason.NoInventoryRecord => NoShopifyRecordReason,
            _ => "Shopify stock for this variant is not known.",
        };
    }
}
