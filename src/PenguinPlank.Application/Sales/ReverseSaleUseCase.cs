using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Sales;

namespace PenguinPlank.Application.Sales;

/// <summary>
/// Reverses a whole sale under an idempotency key. It writes one linked reversal sale and one compensating Return
/// movement for only the quantity not already returned, and it leaves the original sale, its lines, and the ledger rows
/// unchanged (requirements 10.8 to 10.13).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> The actor must be an Owner. The idempotency key and the request shape are validated next. A
/// request that fails any of them never reaches the idempotency pipeline or the store, so it writes nothing and
/// consumes no key. A valid request runs through <see cref="IdempotencyPipeline"/>, and everything else is decided
/// inside one <see cref="ITransactionRunner"/> transaction.
/// </para>
/// <para>
/// <b>What is reversed.</b> The store locks the sale and its lines before it reads the returned quantities, so a return
/// that is in flight finishes first and the reversal sees its quantity. <see cref="SaleReversalPolicy"/> then gives the
/// quantity left on each line (sold minus returned) and refuses a second reversal with
/// <see cref="ErrorCode.SaleAlreadyReversed"/>. The compensating movement puts that quantity back at the Location the
/// sale consumed from. A line whose whole quantity was already returned adds nothing to it.
/// </para>
/// <para>
/// <b>Serialized pieces.</b> A piece on a line that still has quantity to reverse has its Sold disposition ended by one
/// conditional update, which sets it to Returned so it can be sold again. A piece already returned keeps the
/// disposition its return gave it.
/// </para>
/// <para>
/// <b>Failure and audit.</b> Any failure rolls the whole transaction back and is recorded against the key, so a retry
/// replays it. The use case adds no audit code: the EF audit interceptor writes an <c>AuditEntry</c> for each inserted
/// row in the same transaction, attributed to the current <see cref="ActorContext"/> (requirement 10.13).
/// </para>
/// </remarks>
public sealed class ReverseSaleUseCase
{
    /// <summary>The idempotency operation name of a reverse-sale command.</summary>
    public const string ReverseSaleOperation = "ReverseSale";

    private const string RejectedPrefix = "rejected:";

    private readonly ISaleReversalStore _reversalStore;
    private readonly IStockCommandService _stockCommandService;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _businessZone;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="reversalStore">Reads the facts a reversal depends on and writes the reversal.</param>
    /// <param name="stockCommandService">The seam that writes the compensating Return movement and balances.</param>
    /// <param name="transactionRunner">Owns the transaction around the reversal.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <param name="businessZone">The zone in which the local reversal date is anchored.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public ReverseSaleUseCase(
        ISaleReversalStore reversalStore,
        IStockCommandService stockCommandService,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline,
        TimeProvider timeProvider,
        TimeZoneInfo businessZone)
    {
        ArgumentNullException.ThrowIfNull(reversalStore);
        ArgumentNullException.ThrowIfNull(stockCommandService);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(businessZone);

        _reversalStore = reversalStore;
        _stockCommandService = stockCommandService;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
        _timeProvider = timeProvider;
        _businessZone = businessZone;
    }

    /// <summary>Reverses a sale.</summary>
    /// <param name="request">The reversal inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor. Only an Owner may reverse a sale.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The identifier of the reversal sale, or a typed failure: <see cref="ErrorCode.Forbidden"/>,
    /// <see cref="ErrorCode.Validation"/>, <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.SaleAlreadyReversed"/>,
    /// <see cref="ErrorCode.SerializedPieceUnavailable"/>, <see cref="ErrorCode.ArchivedRecord"/>,
    /// <see cref="ErrorCode.StaleVersion"/>, or <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> ReverseAsync(
        ReverseSaleRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, "Only an Owner can reverse a sale.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        if (request.SaleId == Guid.Empty)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "A sale is required.");
        }

        string? reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        Result reasonLength = StockCommandValidator.ValidateReasonLength(reason);
        if (reasonLength.IsFailure)
        {
            return Result.Failure<Guid>(reasonLength.Error);
        }

        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(ReverseSaleOperation),
                PayloadHasher.Compute(JsonSerializer.Serialize(new { saleId = request.SaleId, reason })),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(workToken => ReverseInTransactionAsync(request.SaleId, reason, actor, workToken), token)
                        .ConfigureAwait(false);
                    ResultRef reference = result.IsSuccess
                        ? new ResultRef(result.Value.ToString("D", CultureInfo.InvariantCulture))
                        : new ResultRef(RejectedPrefix + result.Error.Code);
                    return new CommandExecution<Result<Guid>>(result, reference);
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<Guid>(conflict);
        }

        return outcome.WasExecuted ? outcome.Value : Replay(outcome.StoredResult);
    }

    private async Task<Result<Guid>> ReverseInTransactionAsync(
        Guid saleId,
        string? reason,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ReversalSaleFacts? sale = await _reversalStore.LockAndReadFactsAsync(saleId, cancellationToken).ConfigureAwait(false);
        if (sale is null)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The sale does not exist.");
        }

        if (sale.IsReversal)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "A reversal cannot itself be reversed.");
        }

        Result<IReadOnlyList<int>> quantities = SaleReversalPolicy.CalculateReversibleQuantities(
            [.. sale.Lines.Select(line => new SaleLineSnapshot(line.SoldQuantity, line.ReturnedQuantity))],
            sale.AlreadyReversed);
        if (quantities.IsFailure)
        {
            return Result.Failure<Guid>(quantities.Error);
        }

        List<StockLineRequest> compensated = [];
        List<Guid> pieces = [];
        for (int index = 0; index < sale.Lines.Count; index++)
        {
            ReversalLineFacts line = sale.Lines[index];
            int quantity = quantities.Value[index];
            if (quantity == 0)
            {
                continue;
            }

            compensated.Add(new StockLineRequest { VariantId = line.VariantId, PieceId = line.PieceId, Quantity = quantity });
            if (line.PieceId is Guid pieceId)
            {
                pieces.Add(pieceId);
            }
        }

        Guid? movementId = null;
        if (compensated.Count > 0)
        {
            Result<Guid> movement = await CompensateAsync(sale, compensated, pieces, reason, actor, cancellationToken)
                .ConfigureAwait(false);
            if (movement.IsFailure)
            {
                return movement;
            }

            movementId = movement.Value;
        }

        DateOnly today = LocalDateConverter.GetToday(_timeProvider, _businessZone);
        Guid reversalId = await _reversalStore
            .SaveReversalAsync(
                new NewSaleReversalRecord
                {
                    OriginalSaleId = saleId,
                    Channel = sale.Channel,
                    EventId = sale.EventId,
                    ContactId = sale.ContactId,
                    ReversalDate = LocalDateConverter.ToStoredValue(today, _businessZone),
                    Amount = SaleReversalPolicy.CalculateReversedAmount(sale.GrandTotal, sale.RefundedTotal),
                    CompensatingMovementId = movementId,
                },
                cancellationToken)
            .ConfigureAwait(false);
        return Result.Success(reversalId);
    }

    private async Task<Result<Guid>> CompensateAsync(
        ReversalSaleFacts sale,
        List<StockLineRequest> compensated,
        List<Guid> pieces,
        string? reason,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        if (sale.SourceLocationId is not Guid sourceLocationId)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "The Location the sale consumed stock from is not recorded.");
        }

        // Each piece is released first. The stock command then sees a piece held nowhere, as it expects for a return.
        foreach (Guid pieceId in pieces)
        {
            Result ended = await _reversalStore.EndSoldDispositionAsync(pieceId, cancellationToken).ConfigureAwait(false);
            if (ended.IsFailure)
            {
                return Result.Failure<Guid>(ended.Error);
            }
        }

        return await _stockCommandService
            .RecordReturnAsync(
                new ReturnMovementRequest
                {
                    SaleId = sale.SaleId,
                    DestinationLocationId = sourceLocationId,
                    Lines = compensated,
                    Reason = reason,
                },
                actor,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static Result<Guid> Replay(ResultRef? stored)
    {
        string text = stored?.Value ?? string.Empty;
        if (text.StartsWith(RejectedPrefix, StringComparison.Ordinal))
        {
            ErrorCode code = Enum.TryParse(text[RejectedPrefix.Length..], out ErrorCode parsed) && parsed != ErrorCode.None
                ? parsed
                : ErrorCode.Validation;
            return Result.Failure<Guid>(code, "The original request with this idempotency key was rejected.");
        }

        return Guid.TryParse(text, out Guid reversalId)
            ? Result.Success(reversalId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }
}
