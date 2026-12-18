using System.Globalization;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Wholesale;

/// <summary>
/// One reviewed or unresolved imported order line. <c>ProductDescription</c> is the matched product name and its wood.
/// <c>MatchedSku</c> is the matched variant's SKU; <c>SkuVariantId</c> and <c>SkuVariantLabel</c> name the catalog variant
/// whose SKU equals the slip SKU, so a match to a different variant can be spotted and corrected. <c>MatchVerified</c> is
/// true once the owner confirmed a match whose SKU differs from the slip.
/// </summary>
public sealed record FaireOrderLineView(
    Guid Id,
    string? Sku,
    string Description,
    int Quantity,
    decimal UnitPrice,
    Guid? VariantId,
    string? VariantLabel,
    string ETag,
    string? ProductDescription = null,
    string? MatchedSku = null,
    Guid? SkuVariantId = null,
    string? SkuVariantLabel = null,
    bool MatchVerified = false);

/// <summary>An imported order and its lines, its Shopify link, whether it has shipped and its source ("Faire" or "Etsy").</summary>
public sealed record FaireOrderView(
    Guid Id,
    string OrderNumber,
    DateOnly OrderDate,
    DateOnly ShipDate,
    IReadOnlyList<FaireOrderLineView> Lines,
    string ETag = "",
    string? ShopifyOrderReference = null,
    DateTimeOffset? ShippedAtUtc = null,
    string? RetailerName = null,
    bool RetailerNameSetManually = false,
    string Source = "Faire",
    bool IsExcluded = false);

/// <summary>
/// The deadline facts of one open customer order that every signed-in role may see: no prices, line text or links that
/// only the Owner manages.
/// </summary>
/// <param name="OrderId">The stored order.</param>
/// <param name="Channel">The sales channel, for example "Faire".</param>
/// <param name="OrderNumber">The channel's order number.</param>
/// <param name="RetailerName">The retailer, or <see langword="null"/> when unknown.</param>
/// <param name="ShipDate">The ship-by date.</param>
/// <param name="OrderedUnits">The units ordered.</param>
public sealed record OrderDeadlineView(Guid OrderId, string Channel, string OrderNumber, string? RetailerName, DateOnly ShipDate, int OrderedUnits);

/// <summary>The result of importing a packing slip.</summary>
/// <param name="OrderId">The new or existing order.</param>
/// <param name="AlreadyCataloged">Whether the order was already cataloged, so only its retailer name could change.</param>
/// <param name="RetailerNameUpdated">Whether the slip's retailer name was stored.</param>
public sealed record FaireImportOutcome(Guid OrderId, bool AlreadyCataloged, bool RetailerNameUpdated);

/// <summary>Persistence and parsing boundary for Faire and Etsy packing slips.</summary>
public interface IFaireOrderCatalog
{
    Task<IReadOnlyList<FaireOrderView>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Lists the deadline facts of every open (not shipped) order.</summary>
    Task<IReadOnlyList<OrderDeadlineView>> ListOpenDeadlinesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Imports a packing slip. A slip for an order already cataloged only updates its retailer name, and keeps a name the
    /// owner entered by hand unless <paramref name="replaceManualRetailerName"/> is set.
    /// </summary>
    Task<Result<FaireImportOutcome>> ImportAsync(byte[] pdf, bool replaceManualRetailerName, CancellationToken cancellationToken);

    /// <summary>Sets the retailer name by hand, or clears it with a blank name so a later import can fill it.</summary>
    Task<Result> SetRetailerNameAsync(Guid orderId, string? retailerName, string eTag, CancellationToken cancellationToken);
    Task<Result> MapLineAsync(Guid lineId, Guid variantId, string eTag, CancellationToken cancellationToken);

    /// <summary>Confirms a line's match whose catalog SKU differs from the slip SKU.</summary>
    Task<Result> VerifyLineMatchAsync(Guid lineId, string eTag, CancellationToken cancellationToken);

    /// <summary>Links the order to the Shopify order it was entered as, or removes the link when the reference is null.</summary>
    Task<Result> LinkShopifyOrderAsync(Guid orderId, string? shopifyOrderReference, string eTag, CancellationToken cancellationToken);

    /// <summary>Marks the order shipped (no longer open) or reopens it.</summary>
    Task<Result> SetShippedAsync(Guid orderId, bool shipped, string eTag, CancellationToken cancellationToken);

    /// <summary>
    /// Retrieves removal eligibility and planning impact information for a wholesale order.
    /// </summary>
    /// <param name="orderId">The unique identifier of the wholesale order.</param>
    /// <param name="cancellationToken">Cancellation token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Result{T}"/> containing <see cref="OrderRemovalInfo"/> on success,
    /// or a <see cref="BusinessError"/> if the order does not exist.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Returns information needed to display removal or exclusion UI, including:
    /// </para>
    /// <list type="bullet">
    /// <item>Whether the order can be safely removed (no workshop or fulfillment history).</item>
    /// <item>Current exclusion status and marketplace details.</item>
    /// <item>Detailed breakdown of affected product variants and unit quantities.</item>
    /// </list>
    /// <para>
    /// This method is read-only and does not modify order state.
    /// </para>
    /// </remarks>
    Task<Result<OrderRemovalInfo>> GetRemovalInfoAsync(
        Guid orderId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Removes a wholesale order if it has no workshop or fulfillment history.
    /// </summary>
    /// <param name="orderId">The unique identifier of the wholesale order to remove.</param>
    /// <param name="etag">
    /// The concurrency token for optimistic locking. Must match the current order version.
    /// </param>
    /// <param name="excludeAfterRemoval">
    /// If true and removal fails due to history, automatically excludes the order from planning
    /// instead of returning an error.
    /// </param>
    /// <param name="cancellationToken">Cancellation token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Result{T}"/> containing the removed order ID on success,
    /// or a <see cref="BusinessError"/> if removal is not permitted or the etag is stale.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Removes the order and all associated line items from the database. This operation is
    /// permanent and irreversible.
    /// </para>
    /// <para>
    /// Removal is only permitted when:
    /// </para>
    /// <list type="bullet">
    /// <item>No ProductionPlans or ProductionBatches reference the order.</item>
    /// <item>The order has not been shipped (ShippedAtUtc is null).</item>
    /// <item>No Shopify order link exists.</item>
    /// </list>
    /// <para>
    /// If <paramref name="excludeAfterRemoval"/> is true and the order has history that
    /// prevents removal, the operation will instead exclude the order from production planning
    /// and return success. This provides a fallback for UI workflows that want to "remove"
    /// orders regardless of history.
    /// </para>
    /// <para>
    /// Uses optimistic concurrency through the etag parameter to prevent concurrent modifications.
    /// </para>
    /// </remarks>
    Task<Result<Guid>> RemoveOrderAsync(
        Guid orderId,
        string etag,
        bool excludeAfterRemoval,
        CancellationToken cancellationToken);

    /// <summary>
    /// Excludes a wholesale order from production planning while preserving all data.
    /// </summary>
    /// <param name="orderId">The unique identifier of the wholesale order to exclude.</param>
    /// <param name="etag">
    /// The concurrency token for optimistic locking. Must match the current order version.
    /// </param>
    /// <param name="reason">
    /// Optional reason for exclusion. Stored for audit and future reference.
    /// </param>
    /// <param name="cancellationToken">Cancellation token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Result{T}"/> containing the excluded order ID on success,
    /// or a <see cref="BusinessError"/> if the order does not exist or the etag is stale.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Sets the ExcludedFromPlanning flag to true, removing the order from active production
    /// planning queries while retaining all order, line item, and history data.
    /// </para>
    /// <para>
    /// Exclusion is appropriate when:
    /// </para>
    /// <list type="bullet">
    /// <item>An order was entered in error but has production history.</item>
    /// <item>An order is cancelled but fulfillment records must be preserved.</item>
    /// <item>An order should not influence future production decisions.</item>
    /// </list>
    /// <para>
    /// Excluded orders can be restored using <see cref="RestoreOrderAsync"/>.
    /// </para>
    /// <para>
    /// Uses optimistic concurrency through the etag parameter to prevent concurrent modifications.
    /// </para>
    /// </remarks>
    Task<Result<Guid>> ExcludeOrderAsync(
        Guid orderId,
        string etag,
        string? reason,
        CancellationToken cancellationToken);

    /// <summary>
    /// Restores a previously excluded wholesale order to active production planning.
    /// </summary>
    /// <param name="orderId">The unique identifier of the wholesale order to restore.</param>
    /// <param name="etag">
    /// The concurrency token for optimistic locking. Must match the current order version.
    /// </param>
    /// <param name="cancellationToken">Cancellation token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Result{T}"/> containing the restored order ID on success,
    /// or a <see cref="BusinessError"/> if the order does not exist, is not excluded,
    /// or the etag is stale.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Sets the ExcludedFromPlanning flag to false, returning the order to active production
    /// planning queries.
    /// </para>
    /// <para>
    /// This operation is only valid for orders that are currently excluded. Attempting to
    /// restore a non-excluded order returns an error.
    /// </para>
    /// <para>
    /// Uses optimistic concurrency through the etag parameter to prevent concurrent modifications.
    /// </para>
    /// </remarks>
    Task<Result<Guid>> RestoreOrderAsync(
        Guid orderId,
        string etag,
        CancellationToken cancellationToken);
}

/// <summary>Imports a packing slip using the standard mutation replay protocol.</summary>
public sealed class ImportFaireOrder(IFaireOrderCatalog catalog, IdempotencyPipeline idempotency)
{
    private const string RejectedPrefix = "rejected:";
    private const char Separator = ';';

    /// <summary>Imports a packing slip, or updates the retailer name of an order already cataloged.</summary>
    /// <param name="pdf">The packing slip.</param>
    /// <param name="replaceManualRetailerName">Whether a retailer name the owner entered by hand may be replaced by the slip's.</param>
    /// <param name="key">The idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The outcome, or a typed failure.</returns>
    public async Task<Result<FaireImportOutcome>> ExecuteAsync(
        byte[] pdf, bool replaceManualRetailerName, string? key, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<FaireImportOutcome>(ErrorCode.Forbidden, "Only the owner can import orders.");
        }

        if (string.IsNullOrWhiteSpace(key) || key.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<FaireImportOutcome>(ErrorCode.Validation, "A valid idempotency key is required.");
        }

        // The replace choice is part of the request, so the same key with a different choice is a conflict, not a replay.
        byte[] payload = [.. pdf, replaceManualRetailerName ? (byte)1 : (byte)0];
        var outcome = await idempotency.ExecuteAsync(
            new IdempotencyKey(key), Caller.FromActor(actor), new Operation("ImportFaireOrder"), PayloadHasher.Compute(payload),
            async token =>
            {
                Result<FaireImportOutcome> result = await catalog.ImportAsync(pdf, replaceManualRetailerName, token).ConfigureAwait(false);
                return new CommandExecution<Result<FaireImportOutcome>>(result,
                    new ResultRef(result.IsSuccess ? Encode(result.Value) : RejectedPrefix + result.Error.Code));
            }, cancellationToken).ConfigureAwait(false);
        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<FaireImportOutcome>(conflict);
        }

        if (outcome.WasExecuted)
        {
            return outcome.Value;
        }

        string? stored = outcome.StoredResult?.Value;
        if (stored is null)
        {
            return Result.Failure<FaireImportOutcome>(ErrorCode.IdempotencyConflict, "The original import is still pending. Refresh orders before retrying.");
        }

        if (Decode(stored) is FaireImportOutcome replayed)
        {
            return Result.Success(replayed);
        }

        if (stored.StartsWith(RejectedPrefix, StringComparison.Ordinal)
            && Enum.TryParse(stored[RejectedPrefix.Length..], out ErrorCode code) && code != ErrorCode.None)
        {
            return Result.Failure<FaireImportOutcome>(code, "The original import was rejected. Review the packing slip and try again.");
        }

        throw new InvalidOperationException("The saved import result is invalid.");
    }

    private static string Encode(FaireImportOutcome outcome) =>
        string.Join(
            Separator,
            outcome.OrderId.ToString("D", CultureInfo.InvariantCulture),
            outcome.AlreadyCataloged ? "1" : "0",
            outcome.RetailerNameUpdated ? "1" : "0");

    // Earlier imports stored only the order id; those replay as a new import with no name change.
    private static FaireImportOutcome? Decode(string stored)
    {
        string[] parts = stored.Split(Separator);
        if (!Guid.TryParse(parts[0], out Guid id))
        {
            return null;
        }

        return new FaireImportOutcome(id, parts.Length > 1 && parts[1] == "1", parts.Length > 2 && parts[2] == "1");
    }
}
