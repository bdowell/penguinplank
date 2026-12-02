using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Markets;

/// <summary>The inputs of a return-stock command.</summary>
/// <param name="EventId">The Event whose stock comes back.</param>
/// <param name="Lines">The variants, pieces and quantities to return. A partial quantity is allowed.</param>
public sealed record ReturnEventStockRequest(Guid EventId, IReadOnlyList<StockLineRequest> Lines);

/// <summary>
/// Moves stock from an Event Location back to the Workshop Location by an explicit transfer (requirements 8.7, 8.8).
/// </summary>
/// <remarks>
/// <para>
/// A partial quantity is allowed, and a request for more than the Event Location holds is refused by the stock command
/// service, which decreases the balance with a single conditional update. The refusal leaves every balance and ledger
/// unchanged, and it is recorded against the idempotency key, so a retry replays it.
/// </para>
/// <para>
/// A serialized piece must be named, and it moves only if its current Location is the Event Location. The transfer
/// updates the piece's Location in the same transaction (requirement 8.12). Returning stock never changes an
/// allocation or a packed quantity.
/// </para>
/// </remarks>
public sealed class ReturnEventStockUseCase
{
    /// <summary>The idempotency operation name of a return-stock command.</summary>
    public const string ReturnOperation = "ReturnEventStock";

    private const string RejectedPrefix = "rejected:";

    private readonly IEventStockStore _eventStockStore;
    private readonly IStockCommandService _stockCommandService;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="eventStockStore">Reads the Event and the Locations to move between.</param>
    /// <param name="stockCommandService">The seam that writes the transfer movement and balances.</param>
    /// <param name="transactionRunner">Owns the transaction around the transfer.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public ReturnEventStockUseCase(
        IEventStockStore eventStockStore,
        IStockCommandService stockCommandService,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline)
    {
        ArgumentNullException.ThrowIfNull(eventStockStore);
        ArgumentNullException.ThrowIfNull(stockCommandService);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);

        _eventStockStore = eventStockStore;
        _stockCommandService = stockCommandService;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
    }

    /// <summary>Returns stock from an Event to the Workshop.</summary>
    /// <param name="request">The Event and the lines to return.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The transfer movement identifier, or a typed failure: <see cref="ErrorCode.Validation"/>,
    /// <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.InsufficientStock"/> when a line exceeds what the Event
    /// Location holds, <see cref="ErrorCode.SerializedPieceUnavailable"/>, or <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> ReturnAsync(
        ReturnEventStockRequest request,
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

        Result shape = request.EventId == Guid.Empty
            ? Result.Failure(ErrorCode.Validation, "An event is required.")
            : StockCommandValidator.ValidateLines(request.Lines);
        if (shape.IsFailure)
        {
            return Result.Failure<Guid>(shape.Error);
        }

        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(ReturnOperation),
                PayloadHasher.Compute(BuildPayload(request)),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(workToken => TransferBackAsync(request, actor, workToken), token)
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

    private static string BuildPayload(ReturnEventStockRequest request) =>
        JsonSerializer.Serialize(new
        {
            eventId = request.EventId,
            lines = request.Lines.Select(line => new { line.VariantId, line.PieceId, line.Quantity }),
        });

    private async Task<Result<Guid>> TransferBackAsync(
        ReturnEventStockRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        EventStockContext? context = await _eventStockStore
            .GetContextAsync(request.EventId, cancellationToken)
            .ConfigureAwait(false);
        if (context is null)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The event does not exist.");
        }

        if (context.EventLocationId is not Guid eventLocationId || context.WorkshopLocationId is not Guid workshopLocationId)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The workshop or event location does not exist.");
        }

        var transfer = new TransferStockRequest
        {
            SourceLocationId = eventLocationId,
            DestinationLocationId = workshopLocationId,
            Lines = request.Lines,
            Reason = $"Returned from event {request.EventId:D}",
        };

        return await _stockCommandService.TransferAsync(transfer, actor, cancellationToken).ConfigureAwait(false);
    }

    private static Result<Guid> Replay(ResultRef? stored)
    {
        string text = stored?.Value ?? string.Empty;
        if (text.StartsWith(RejectedPrefix, StringComparison.Ordinal))
        {
            ErrorCode code = Enum.TryParse(text[RejectedPrefix.Length..], out ErrorCode parsed) && parsed != ErrorCode.None
                ? parsed
                : ErrorCode.Validation;
            return Result.Failure<Guid>(code, "The original request was refused.");
        }

        return Guid.TryParse(text, out Guid movementId)
            ? Result.Success(movementId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }
}
