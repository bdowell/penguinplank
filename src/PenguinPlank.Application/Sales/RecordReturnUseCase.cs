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
/// Records a return against one sale line under an idempotency key: it validates the request, judges the quantity
/// against what was sold, and writes the Return movement, the serialized piece change, and the return record in one
/// transaction (requirements 10.1 to 10.7, 10.13).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> The idempotency key and the request shape are validated first. A request that fails them
/// never reaches the idempotency pipeline or the store, so it writes nothing and consumes no key. A valid request runs
/// through <see cref="IdempotencyPipeline"/>, and everything else is decided inside one <see cref="ITransactionRunner"/>
/// transaction.
/// </para>
/// <para>
/// <b>Cumulative quantity.</b> The store takes an update lock on the sale line before it reads the quantity already
/// returned. Two simultaneous returns of one line therefore queue, and <see cref="ReturnQuantityPolicy"/> judges the
/// second against the committed total of the first (requirement 10.2).
/// </para>
/// <para>
/// <b>Dispositions.</b> Restock adds the quantity to the selected Workshop or Event Location. Quarantine adds it to the
/// Quarantine Location, which Available_Stock excludes. Both go through <see cref="IStockCommandService"/>, which joins
/// the open transaction. Scrap records the quantity and reason and writes no movement, so no saleable balance rises. A
/// Restocked serialized piece has its Sold disposition ended by one conditional update, so it can be sold again; a
/// quarantined or scrapped piece stays Sold and cannot be (requirements 10.3 to 10.6).
/// </para>
/// <para>
/// <b>Failure and audit.</b> Any failure rolls the whole transaction back and is recorded against the key, so a retry
/// replays it. A retry after a failure needs a new key. The use case adds no audit code: the EF audit interceptor
/// writes an <c>AuditEntry</c> for each inserted row in the same transaction, attributed to the current
/// <see cref="ActorContext"/> (requirement 10.13).
/// </para>
/// </remarks>
public sealed class RecordReturnUseCase
{
    /// <summary>The idempotency operation name of a record-return command.</summary>
    public const string RecordReturnOperation = "RecordReturn";

    private const string RejectedPrefix = "rejected:";

    private readonly ISaleReturnStore _returnStore;
    private readonly IStockCommandService _stockCommandService;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _businessZone;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="returnStore">Reads the facts a return depends on and writes the return.</param>
    /// <param name="stockCommandService">The seam that writes the Return movement and balances.</param>
    /// <param name="transactionRunner">Owns the transaction around the return.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <param name="businessZone">The zone in which the local return date is anchored.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public RecordReturnUseCase(
        ISaleReturnStore returnStore,
        IStockCommandService stockCommandService,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline,
        TimeProvider timeProvider,
        TimeZoneInfo businessZone)
    {
        ArgumentNullException.ThrowIfNull(returnStore);
        ArgumentNullException.ThrowIfNull(stockCommandService);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(businessZone);

        _returnStore = returnStore;
        _stockCommandService = stockCommandService;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
        _timeProvider = timeProvider;
        _businessZone = businessZone;
    }

    /// <summary>Records a return.</summary>
    /// <param name="request">The return inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The return identifier, or a typed failure: <see cref="ErrorCode.Validation"/>, <see cref="ErrorCode.NotFound"/>,
    /// <see cref="ErrorCode.ReturnExceedsSoldQuantity"/>, <see cref="ErrorCode.SerializedPieceUnavailable"/>,
    /// <see cref="ErrorCode.ArchivedRecord"/>, <see cref="ErrorCode.StaleVersion"/>, or
    /// <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> RecordAsync(
        RecordReturnRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        Result<ValidatedReturn> validated = Validate(request);
        if (validated.IsFailure)
        {
            return Result.Failure<Guid>(validated.Error);
        }

        ValidatedReturn decided = validated.Value;
        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(RecordReturnOperation),
                PayloadHasher.Compute(BuildPayload(request.SaleId, decided)),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(workToken => ReturnAsync(request.SaleId, decided, actor, workToken), token)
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

    private static Result<ValidatedReturn> Validate(RecordReturnRequest request)
    {
        if (request.SaleId == Guid.Empty)
        {
            return Result.Failure<ValidatedReturn>(ErrorCode.Validation, "A sale is required.");
        }

        if (request.SaleLineId is not Guid saleLineId || saleLineId == Guid.Empty)
        {
            return Result.Failure<ValidatedReturn>(ErrorCode.Validation, "The original sale line is required.");
        }

        if (request.Quantity is not int quantity)
        {
            return Result.Failure<ValidatedReturn>(ErrorCode.Validation, "A return quantity is required.");
        }

        // Nothing has been returned yet and the sold quantity is unknown here, so this only rejects a non-positive quantity.
        Result positive = ReturnQuantityPolicy.ValidateWithinSoldQuantity(quantity, 0, int.MaxValue);
        if (positive.IsFailure)
        {
            return Result.Failure<ValidatedReturn>(positive.Error);
        }

        if (!ReturnDispositionNames.TryParse(request.Disposition, out ReturnDisposition disposition))
        {
            return Result.Failure<ValidatedReturn>(
                ErrorCode.Validation,
                "The return disposition must be Restock, Quarantine, or Scrap.");
        }

        Result<decimal> refund = ReturnRequestPolicy.NormalizeRefund(request.RefundAmount);
        if (refund.IsFailure)
        {
            return Result.Failure<ValidatedReturn>(refund.Error);
        }

        Result selection = ReturnRequestPolicy.ValidateSelection(disposition, request.LocationId, request.Reason);
        if (selection.IsFailure)
        {
            return Result.Failure<ValidatedReturn>(selection.Error);
        }

        string? reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        return Result.Success(new ValidatedReturn(saleLineId, quantity, refund.Value, disposition, request.LocationId, reason));
    }

    private static string BuildPayload(Guid saleId, ValidatedReturn decided) =>
        JsonSerializer.Serialize(new
        {
            saleId,
            saleLineId = decided.SaleLineId,
            quantity = decided.Quantity,
            refundAmount = decided.RefundAmount,
            disposition = ReturnDispositionNames.ToStored(decided.Disposition),
            locationId = decided.LocationId,
            reason = decided.Reason,
        });

    private async Task<Result<Guid>> ReturnAsync(
        Guid saleId,
        ValidatedReturn decided,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ReturnLineFacts? line = await _returnStore
            .LockAndReadFactsAsync(saleId, decided.SaleLineId, cancellationToken)
            .ConfigureAwait(false);
        if (line is null)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The sale has no such line.");
        }

        // A reversal already put the unreturned quantity back, so a later return would restore stock twice.
        if (line.SaleIsReversed)
        {
            return Result.Failure<Guid>(ErrorCode.SaleAlreadyReversed, "The sale has been reversed, so it accepts no further return.");
        }

        Result quantity = ReturnQuantityPolicy.ValidateWithinSoldQuantity(decided.Quantity, line.ReturnedQuantity, line.SoldQuantity);
        if (quantity.IsFailure)
        {
            return Result.Failure<Guid>(quantity.Error);
        }

        if (line.PieceId is not null)
        {
            Result pieceState = line.PieceDisposition is SaleDisposition disposition
                ? ReturnRequestPolicy.ValidatePieceIsSold(disposition)
                : Result.Failure(ErrorCode.SerializedPieceUnavailable, "The serialized piece is not currently sold.");
            if (pieceState.IsFailure)
            {
                return Result.Failure<Guid>(pieceState.Error);
            }
        }

        Result<Guid?> destination = await ResolveDestinationAsync(decided, cancellationToken).ConfigureAwait(false);
        if (destination.IsFailure)
        {
            return Result.Failure<Guid>(destination.Error);
        }

        Guid? movementId = null;
        if (destination.Value is Guid destinationLocationId)
        {
            Result<Guid> movement = await MoveStockAsync(saleId, line, decided, destinationLocationId, actor, cancellationToken)
                .ConfigureAwait(false);
            if (movement.IsFailure)
            {
                return movement;
            }

            movementId = movement.Value;
        }

        DateOnly today = LocalDateConverter.GetToday(_timeProvider, _businessZone);
        Guid returnId = await _returnStore
            .SaveReturnAsync(
                new NewSaleReturnRecord
                {
                    SaleId = saleId,
                    SaleLineId = decided.SaleLineId,
                    ReturnDate = LocalDateConverter.ToStoredValue(today, _businessZone),
                    Quantity = decided.Quantity,
                    RefundAmount = decided.RefundAmount,
                    Disposition = decided.Disposition,
                    Reason = decided.Reason,
                    CompensatingMovementId = movementId,
                },
                cancellationToken)
            .ConfigureAwait(false);
        return Result.Success(returnId);
    }

    // The Location that receives the stock. A Scrap has none, which is a successful null.
    private async Task<Result<Guid?>> ResolveDestinationAsync(ValidatedReturn decided, CancellationToken cancellationToken)
    {
        switch (decided.Disposition)
        {
            case ReturnDisposition.Restock:
                // ReturnRequestPolicy.ValidateSelection requires a Location for a Restock.
                Guid selectedId = decided.LocationId!.Value;
                ReturnLocationFacts? selected = await _returnStore.GetLocationAsync(selectedId, cancellationToken).ConfigureAwait(false);
                if (selected is null)
                {
                    return Result.Failure<Guid?>(ErrorCode.NotFound, "The location does not exist.");
                }

                Result restockable = ReturnRequestPolicy.ValidateRestockLocation(selected.Type);
                return restockable.IsFailure ? Result.Failure<Guid?>(restockable.Error) : Result.Success<Guid?>(selectedId);
            case ReturnDisposition.Quarantine:
                Guid? quarantineId = await _returnStore.GetQuarantineLocationIdAsync(cancellationToken).ConfigureAwait(false);
                return quarantineId is null
                    ? Result.Failure<Guid?>(ErrorCode.NotFound, "There is no active Quarantine Location.")
                    : Result.Success(quarantineId);
            default:
                return Result.Success<Guid?>(null);
        }
    }

    private async Task<Result<Guid>> MoveStockAsync(
        Guid saleId,
        ReturnLineFacts line,
        ValidatedReturn decided,
        Guid destinationLocationId,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        // The piece is released first. The stock command then sees a piece held nowhere, as it expects for a return.
        if (decided.Disposition == ReturnDisposition.Restock && line.PieceId is Guid pieceId)
        {
            Result ended = await _returnStore.EndSoldDispositionAsync(pieceId, cancellationToken).ConfigureAwait(false);
            if (ended.IsFailure)
            {
                return Result.Failure<Guid>(ended.Error);
            }
        }

        return await _stockCommandService
            .RecordReturnAsync(
                new ReturnMovementRequest
                {
                    SaleId = saleId,
                    DestinationLocationId = destinationLocationId,
                    Lines =
                    [
                        new StockLineRequest
                        {
                            VariantId = line.VariantId,
                            PieceId = line.PieceId,
                            Quantity = decided.Quantity,
                        },
                    ],
                    Reason = decided.Reason,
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

        return Guid.TryParse(text, out Guid returnId)
            ? Result.Success(returnId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }

    private sealed record ValidatedReturn(
        Guid SaleLineId,
        int Quantity,
        decimal RefundAmount,
        ReturnDisposition Disposition,
        Guid? LocationId,
        string? Reason);
}
