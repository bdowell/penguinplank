using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.ShopifySync;

/// <summary>Updates Shopify and reconciles the affected local inventory balance.</summary>
public sealed class UpdateShopifyInventoryUseCase(
    IShopifyInventoryTargetStore targets, IShopifyInventoryWriter shopify,
    IShopifySyncStore store, IStockCommandService stock, IIdentifierGenerator identifiers, TimeProvider timeProvider)
{
    public async Task<Result<bool>> ExecuteAsync(
        Guid connectionId, Guid variantId, string locationId, int expected, int quantity,
        ActorContext actor, CancellationToken cancellationToken)
    {
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<bool>(ErrorCode.Forbidden, "Only an Owner can update Shopify inventory.");
        }

        if (quantity < 0 || string.IsNullOrWhiteSpace(locationId))
        {
            return Result.Failure<bool>(ErrorCode.Validation, "Choose a location and enter a non-negative quantity.");
        }

        if (!ShopifySyncGate.TryEnter(connectionId))
        {
            return Result.Failure<bool>(ErrorCode.Validation, "A Shopify inventory update or sync is already running for this connection.");
        }

        try
        {
            Result<ShopifyInventoryTarget> target = await targets.ResolveAsync(connectionId, variantId, cancellationToken).ConfigureAwait(false);
            if (target.IsFailure)
            {
                return Result.Failure<bool>(target.Error);
            }

            Result<IReadOnlyList<ShopifyInventoryAtLocation>> current = await shopify.ReadAvailableAsync(
                target.Value.Store, target.Value.InventoryItemId, cancellationToken).ConfigureAwait(false);
            if (current.IsFailure)
            {
                return Result.Failure<bool>(current.Error);
            }

            ShopifyInventoryAtLocation? location = current.Value.FirstOrDefault(item => item.LocationId == locationId);
            if (location is null)
            {
                return Result.Failure<bool>(ErrorCode.Validation, "The variant is not stocked at this Shopify location.");
            }

            if (location.Available != expected)
            {
                return Result.Failure<bool>(ErrorCode.StaleVersion, "Shopify inventory changed. Reload the current quantity and try again.");
            }

            Result updated = await shopify.SetAvailableAsync(target.Value.Store, target.Value.InventoryItemId, locationId,
                expected, quantity, identifiers.NewId().ToString("D"), cancellationToken).ConfigureAwait(false);
            if (updated.IsFailure)
            {
                return Result.Failure<bool>(updated.Error);
            }

            Result<IReadOnlyList<ShopifyInventoryAtLocation>> confirmed = await shopify.ReadAvailableAsync(
                target.Value.Store, target.Value.InventoryItemId, cancellationToken).ConfigureAwait(false);
            if (confirmed.IsFailure)
            {
                return Result.Success(false);
            }

            ShopifyInventoryAtLocation? latest = confirmed.Value.FirstOrDefault(item => item.LocationId == locationId);
            if (latest is null)
            {
                return Result.Success(false);
            }

            await store.UpsertInventorySnapshotAsync(target.Value.Connection.Id,
                new InventorySnapshotRow(target.Value.InventoryItemId, latest.LocationId, latest.LocationName, latest.Available, latest.Committed, latest.OnHand),
                timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);

            // Only the workshop's Shopify location is local stock. An update at another Shopify location is kept in the
            // snapshot above but does not create or change a local location.
            string? workshop = await store.GetWorkshopShopifyLocationIdAsync(target.Value.Connection.Id, cancellationToken).ConfigureAwait(false);
            if (workshop is not null && !string.Equals(latest.LocationId, workshop, StringComparison.Ordinal))
            {
                return Result.Success(true);
            }

            Guid localLocation = await store.EnsureLocationAsync(target.Value.Connection,
                new ShopifyLocation(latest.LocationId, latest.LocationName), cancellationToken).ConfigureAwait(false);
            IReadOnlyDictionary<(Guid VariantId, Guid LocationId), int> quantities = await store.GetQuantitiesAsync(
                [variantId], [localLocation], cancellationToken).ConfigureAwait(false);
            long delta = (long)Math.Max(0, latest.Available) - quantities.GetValueOrDefault((variantId, localLocation));
            if (delta == 0)
            {
                return Result.Success(true);
            }

            if (delta is < int.MinValue or > int.MaxValue)
            {
                return Result.Success(false);
            }

            Result<Guid> corrected = await stock.RecordCorrectionAsync(new CorrectionRequest
            {
                LocationId = localLocation,
                VariantId = variantId,
                SignedQuantity = (int)delta,
                Reason = "Shopify inventory update",
            }, actor, cancellationToken).ConfigureAwait(false);
            return Result.Success(corrected.IsSuccess);
        }
        finally
        {
            ShopifySyncGate.Exit(connectionId);
        }
    }
}
