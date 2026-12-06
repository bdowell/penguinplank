using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Fulfillment;

/// <summary>A Shopify location the sync has seen, and whether it is the workshop.</summary>
/// <param name="ConnectionId">The Shopify connection.</param>
/// <param name="ShopifyLocationId">The Shopify location global id.</param>
/// <param name="Name">The Shopify location name.</param>
/// <param name="IsWorkshop">Whether this Shopify location is the workshop.</param>
/// <param name="UnitsReported">The units Shopify reported at this location at the last sync.</param>
public sealed record ShopifyLocationChoice(Guid ConnectionId, string ShopifyLocationId, string Name, bool IsWorkshop, int UnitsReported);

/// <summary>A non-zero balance held at a local location that is being retired.</summary>
/// <param name="LocationId">The local location.</param>
/// <param name="VariantId">The variant.</param>
/// <param name="Quantity">The quantity on hand.</param>
public sealed record RetiredBalance(Guid LocationId, Guid VariantId, int Quantity);

/// <summary>Persistence boundary for choosing which Shopify location is the workshop.</summary>
public interface IWorkshopShopifyLocationStore
{
    /// <summary>Lists the Shopify locations the sync has mapped, with the one mapped to the workshop marked.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<IReadOnlyList<ShopifyLocationChoice>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Finds the local locations that choosing <paramref name="shopifyLocationId"/> retires: every Shopify-type location
    /// the sync created for this connection. The workshop and event locations are never retired.
    /// </summary>
    /// <param name="connectionId">The Shopify connection.</param>
    /// <param name="shopifyLocationId">The Shopify location that becomes the workshop.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Their non-zero balances, or a failure when the connection, the location or the workshop is not found.</returns>
    Task<Result<IReadOnlyList<RetiredBalance>>> FindBalancesToRetireAsync(Guid connectionId, string shopifyLocationId, CancellationToken cancellationToken);

    /// <summary>
    /// Maps <paramref name="shopifyLocationId"/> to the workshop, removes the connection's other location mappings and
    /// deactivates the local locations the sync had created for them, in one save.
    /// </summary>
    /// <param name="connectionId">The Shopify connection.</param>
    /// <param name="shopifyLocationId">The Shopify location that becomes the workshop.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result> MapToWorkshopAsync(Guid connectionId, string shopifyLocationId, CancellationToken cancellationToken);
}

/// <summary>
/// Makes one Shopify location the workshop. The business holds stock in one place, so Shopify's count for that location is
/// the workshop's count, and every other Shopify location is ignored for stock.
/// </summary>
public sealed class WorkshopShopifyLocationService
{
    /// <summary>The reason recorded on the correction that empties a retired location.</summary>
    public const string RetireReason = "Shopify location merged into the Workshop";

    private readonly IWorkshopShopifyLocationStore _store;
    private readonly IStockCommandService _stock;

    /// <summary>Creates the service.</summary>
    /// <param name="store">Reads and writes the location mappings.</param>
    /// <param name="stock">Records the corrections that empty retired locations.</param>
    public WorkshopShopifyLocationService(IWorkshopShopifyLocationStore store, IStockCommandService stock)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(stock);
        _store = store;
        _stock = stock;
    }

    /// <summary>Lists the Shopify locations the owner can choose from.</summary>
    /// <param name="actor">The signed-in actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The choices, or <see cref="ErrorCode.Forbidden"/> for anyone but the owner.</returns>
    public async Task<Result<IReadOnlyList<ShopifyLocationChoice>>> ListAsync(ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<IReadOnlyList<ShopifyLocationChoice>>(ErrorCode.Forbidden, "Only the owner can choose the workshop's Shopify location.");
        }

        return Result.Success(await _store.ListAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Makes the Shopify location the workshop. First every balance at a retired location is corrected to zero through the
    /// ledger, so the change is recorded; then the mapping changes and the retired locations are deactivated. Running it
    /// again after a partial failure finishes the job, because it reads the remaining balances each time.
    /// </summary>
    /// <param name="connectionId">The Shopify connection.</param>
    /// <param name="shopifyLocationId">The Shopify location that becomes the workshop.</param>
    /// <param name="actor">The signed-in actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or the first failure.</returns>
    public async Task<Result> SetAsync(Guid connectionId, string? shopifyLocationId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only the owner can choose the workshop's Shopify location.");
        }

        if (connectionId == Guid.Empty || string.IsNullOrWhiteSpace(shopifyLocationId))
        {
            return Result.Failure(ErrorCode.Validation, "Choose a Shopify location.");
        }

        Result<IReadOnlyList<RetiredBalance>> balances = await _store
            .FindBalancesToRetireAsync(connectionId, shopifyLocationId, cancellationToken)
            .ConfigureAwait(false);
        if (balances.IsFailure)
        {
            return Result.Failure(balances.Error);
        }

        foreach (RetiredBalance balance in balances.Value)
        {
            Result<Guid> corrected = await _stock.RecordCorrectionAsync(
                new CorrectionRequest
                {
                    LocationId = balance.LocationId,
                    VariantId = balance.VariantId,
                    SignedQuantity = -balance.Quantity,
                    Reason = RetireReason,
                },
                actor,
                cancellationToken).ConfigureAwait(false);
            if (corrected.IsFailure)
            {
                return Result.Failure(corrected.Error);
            }
        }

        return await _store.MapToWorkshopAsync(connectionId, shopifyLocationId, cancellationToken).ConfigureAwait(false);
    }
}
