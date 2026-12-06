using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>Resolves existing, quantity-tracked Shopify links and usable credentials.</summary>
public sealed class EfShopifyInventoryTargetStore(PenguinPlankDbContext db, ICredentialStore credentials) : IShopifyInventoryTargetStore
{
    public async Task<Result<ShopifyInventoryTarget>> ResolveAsync(Guid connectionId, Guid variantId, CancellationToken cancellationToken)
    {
        var target = await (
            from link in db.ShopifyVariantLinks.AsNoTracking()
            join connection in db.IntegrationConnections.AsNoTracking() on link.ConnectionId equals connection.Id
            join variant in db.ProductVariants.AsNoTracking() on link.VariantId equals variant.Id
            where connection.Id == connectionId && variant.Id == variantId
            select new
            {
                connection.Platform,
                connection.Account,
                connection.ApiVersion,
                connection.IsPaused,
                variant.TrackingMode,
                link.ShopifyInventoryItemId,
            }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (target is null)
        {
            return Result.Failure<ShopifyInventoryTarget>(ErrorCode.NotFound, "This variant is not linked to the Shopify connection. Sync Shopify first.");
        }

        // A manual update only needs an unpaused connection. Enabled is for automatic syncing, which is off by design.
        if (target.IsPaused || !string.Equals(target.Platform, "Shopify", StringComparison.OrdinalIgnoreCase)
            || target.TrackingMode != TrackingMode.Quantity)
        {
            return Result.Failure<ShopifyInventoryTarget>(ErrorCode.Validation, "The Shopify connection is paused, or the variant is not quantity-tracked.");
        }

        Result<CredentialResolution> credential = await credentials.ResolveAsync(connectionId, cancellationToken).ConfigureAwait(false);
        if (credential.IsFailure)
        {
            return Result.Failure<ShopifyInventoryTarget>(credential.Error);
        }

        if (credential.Value is not { Decision: CredentialUseDecision.Usable, Reference: not null } usable)
        {
            return Result.Failure<ShopifyInventoryTarget>(ErrorCode.Validation, "The Shopify connection has no usable credential.");
        }

        return Result.Success(new ShopifyInventoryTarget(
            new ShopifySyncConnection(connectionId, target.Platform, target.Account, target.ApiVersion),
            new ShopifyStore(target.Account, target.ApiVersion, usable.Reference.Value), target.ShopifyInventoryItemId));
    }
}
