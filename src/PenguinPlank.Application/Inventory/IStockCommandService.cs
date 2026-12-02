using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The single seam through which every Phase B module changes <c>InventoryBalance</c> and appends
/// to the <c>InventoryMovement</c> ledger (requirements 2.1, 2.2, 2.3, 2.6).
/// </summary>
/// <remarks>
/// <para>
/// Defined in Application and implemented in Infrastructure. Each method validates its request,
/// writes the ledger entries and balance updates in one transaction, and returns the new movement's
/// identifier on success. Expected failures (insufficient stock, archived record, unavailable
/// piece, validation) are returned as a failed <see cref="Result{T}"/> carrying a stable error
/// code; no partial write remains on failure.
/// </para>
/// <para>
/// Idempotency-key handling, Owner-only authorization for adjustments, and auditing are applied by
/// the calling use case; the actor is passed explicitly and domain logic never reads
/// <c>HttpContext</c> (coding-standards §2).
/// </para>
/// </remarks>
public interface IStockCommandService
{
    /// <summary>Records a Receipt movement and increases the destination balance.</summary>
    /// <param name="request">The receipt inputs.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The new movement identifier, or a failure.</returns>
    Task<Result<Guid>> ReceiveAsync(ReceiveStockRequest request, ActorContext actor, CancellationToken cancellationToken);

    /// <summary>Records a Transfer movement, decreasing the source and increasing the destination in one transaction.</summary>
    /// <param name="request">The transfer inputs.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The new movement identifier, or a failure.</returns>
    Task<Result<Guid>> TransferAsync(TransferStockRequest request, ActorContext actor, CancellationToken cancellationToken);

    /// <summary>Records a signed Correction movement for an Owner stock adjustment.</summary>
    /// <param name="request">The adjustment inputs, including the required reason.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The new movement identifier, or a failure.</returns>
    Task<Result<Guid>> AdjustAsync(AdjustStockRequest request, ActorContext actor, CancellationToken cancellationToken);

    /// <summary>Records a Damage or Donation movement that decreases the source balance.</summary>
    /// <param name="request">The removal inputs.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The new movement identifier, or a failure.</returns>
    Task<Result<Guid>> RecordDamageOrDonationAsync(DamageOrDonationRequest request, ActorContext actor, CancellationToken cancellationToken);

    /// <summary>Records a Sale movement that decreases the source balance.</summary>
    /// <param name="request">The sale movement inputs.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The new movement identifier, or a failure.</returns>
    Task<Result<Guid>> RecordSaleMovementAsync(SaleMovementRequest request, ActorContext actor, CancellationToken cancellationToken);

    /// <summary>Records a Return movement that increases the destination balance.</summary>
    /// <param name="request">The return movement inputs.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The new movement identifier, or a failure.</returns>
    Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken cancellationToken);

    /// <summary>Records a Correction movement that resolves a reconciliation variance.</summary>
    /// <param name="request">The correction inputs, including the required reason.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The new movement identifier, or a failure.</returns>
    Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken cancellationToken);
}
