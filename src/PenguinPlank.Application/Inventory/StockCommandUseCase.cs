using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Application.Inventory;

/// <summary>
/// Runs the Owner and Staff stock commands (receipt, transfer, adjustment, damage, donation) under an
/// idempotency key, enforcing authorization and input validation before any write (requirements 2.1,
/// 2.3, 2.4, 2.5, 2.6, 2.7, 2.8, 2.9, 2.13, 15.3, 15.4).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> Authorization (an adjustment is Owner only) is decided first, then the
/// idempotency key and the request shape. A rejected request never reaches the idempotency pipeline or
/// <see cref="IStockCommandService"/>, so it writes nothing and consumes no key.
/// </para>
/// <para>
/// <b>Idempotency.</b> A valid request runs through <see cref="IdempotencyPipeline"/>. A first call runs the
/// command once. A repeated key with the same payload returns the original outcome, the same movement
/// identifier or the same failure code, without a second effect (requirement 2.8). A repeated key with a
/// changed payload returns <see cref="ErrorCode.IdempotencyConflict"/> (requirement 2.9). A failed command
/// stores a <c>rejected:</c> reference, so a retry of a rejected request needs a new key.
/// </para>
/// <para>
/// <b>Audit.</b> The use case adds no audit code of its own. <see cref="IStockCommandService"/> saves the
/// movement, its lines, and the balances in one transaction, and the EF audit interceptor writes an
/// <c>AuditEntry</c> for each inserted or changed row in that same transaction, attributed to the current
/// <see cref="ActorContext"/>. The movement also stores the actor identifier (requirements 2.13, 15.3).
/// </para>
/// </remarks>
public sealed class StockCommandUseCase
{
    /// <summary>The idempotency operation name of a receipt.</summary>
    public const string ReceiveOperation = "ReceiveStock";

    /// <summary>The idempotency operation name of a transfer.</summary>
    public const string TransferOperation = "TransferStock";

    /// <summary>The idempotency operation name of an adjustment.</summary>
    public const string AdjustOperation = "AdjustStock";

    /// <summary>The idempotency operation name of a damage.</summary>
    public const string DamageOperation = "RecordDamage";

    /// <summary>The idempotency operation name of a donation.</summary>
    public const string DonationOperation = "RecordDonation";

    private const string RejectedPrefix = "rejected:";

    private readonly IStockCommandService _stockCommandService;
    private readonly IdempotencyPipeline _idempotencyPipeline;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="stockCommandService">The seam that writes movements and balances.</param>
    /// <param name="idempotencyPipeline">Runs each command under its idempotency key.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public StockCommandUseCase(IStockCommandService stockCommandService, IdempotencyPipeline idempotencyPipeline)
    {
        ArgumentNullException.ThrowIfNull(stockCommandService);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);

        _stockCommandService = stockCommandService;
        _idempotencyPipeline = idempotencyPipeline;
    }

    /// <summary>Records a receipt of stock at one location.</summary>
    /// <param name="request">The receipt inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The movement identifier, or a typed failure.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> ReceiveAsync(
        ReceiveStockRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        Result precheck = CheckKey(idempotencyKey);
        if (precheck.IsSuccess)
        {
            precheck = StockCommandValidator.ValidateLocationId(request.LocationId, "The location");
        }

        if (precheck.IsSuccess)
        {
            precheck = ValidateLinesAndReason(request.Lines, request.Reason);
        }

        if (precheck.IsFailure)
        {
            return Result.Failure<Guid>(precheck.Error);
        }

        return await RunAsync(
                ReceiveOperation,
                StockCommandPayload.Build(request),
                // CheckKey succeeded above, so the key is non-empty.
                idempotencyKey!,
                actor,
                token => _stockCommandService.ReceiveAsync(request, actor, token),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Records a transfer of stock between two locations.</summary>
    /// <param name="request">The transfer inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The movement identifier, or a typed failure.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> TransferAsync(
        TransferStockRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        Result precheck = CheckKey(idempotencyKey);
        if (precheck.IsSuccess)
        {
            precheck = StockCommandValidator.ValidateTransferLocations(
                request.SourceLocationId,
                request.DestinationLocationId);
        }

        if (precheck.IsSuccess)
        {
            precheck = ValidateLinesAndReason(request.Lines, request.Reason);
        }

        if (precheck.IsFailure)
        {
            return Result.Failure<Guid>(precheck.Error);
        }

        return await RunAsync(
                TransferOperation,
                StockCommandPayload.Build(request),
                // CheckKey succeeded above, so the key is non-empty.
                idempotencyKey!,
                actor,
                token => _stockCommandService.TransferAsync(request, actor, token),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Records an Owner adjustment as a signed correction. A non-Owner actor is rejected with
    /// <see cref="ErrorCode.Forbidden"/> and a missing reason with <see cref="ErrorCode.Validation"/>,
    /// both before any write (requirements 2.3, 2.4, 2.5).
    /// </summary>
    /// <param name="request">The adjustment inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The movement identifier, or a typed failure.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> AdjustAsync(
        AdjustStockRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, "Only an Owner can adjust stock.");
        }

        Result precheck = CheckKey(idempotencyKey);
        if (precheck.IsSuccess)
        {
            precheck = StockCommandValidator.ValidateLocationId(request.LocationId, "The location");
        }

        if (precheck.IsSuccess)
        {
            precheck = StockCommandValidator.ValidateSignedAdjustment(
                request.VariantId,
                request.SignedQuantity,
                request.Reason);
        }

        if (precheck.IsFailure)
        {
            return Result.Failure<Guid>(precheck.Error);
        }

        return await RunAsync(
                AdjustOperation,
                StockCommandPayload.Build(request),
                // CheckKey succeeded above, so the key is non-empty.
                idempotencyKey!,
                actor,
                token => _stockCommandService.AdjustAsync(request, actor, token),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Records a damage or a donation that removes stock from one location. The movement type of
    /// <paramref name="request"/> selects which (requirement 2.6).
    /// </summary>
    /// <param name="request">The removal inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The movement identifier, or a typed failure.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> RecordRemovalAsync(
        DamageOrDonationRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        Result precheck = CheckKey(idempotencyKey);
        if (precheck.IsSuccess)
        {
            precheck = StockCommandValidator.ValidateRemovalType(request.MovementType);
        }

        if (precheck.IsSuccess)
        {
            precheck = StockCommandValidator.ValidateLocationId(request.SourceLocationId, "The source location");
        }

        if (precheck.IsSuccess)
        {
            precheck = ValidateLinesAndReason(request.Lines, request.Reason);
        }

        if (precheck.IsFailure)
        {
            return Result.Failure<Guid>(precheck.Error);
        }

        string operation = request.MovementType == MovementType.Damage ? DamageOperation : DonationOperation;
        return await RunAsync(
                operation,
                StockCommandPayload.Build(request),
                // CheckKey succeeded above, so the key is non-empty.
                idempotencyKey!,
                actor,
                token => _stockCommandService.RecordDamageOrDonationAsync(request, actor, token),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static Result CheckKey(string? idempotencyKey) =>
        string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength
            ? Result.Failure(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.")
            : Result.Success();

    private static Result ValidateLinesAndReason(IReadOnlyList<StockLineRequest>? lines, string? reason)
    {
        Result linesResult = StockCommandValidator.ValidateLines(lines);
        return linesResult.IsFailure ? linesResult : StockCommandValidator.ValidateReasonLength(reason);
    }

    private async Task<Result<Guid>> RunAsync(
        string operation,
        string payload,
        string idempotencyKey,
        ActorContext actor,
        Func<CancellationToken, Task<Result<Guid>>> command,
        CancellationToken cancellationToken)
    {
        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(operation),
                PayloadHasher.Compute(payload),
                async token =>
                {
                    Result<Guid> result = await command(token).ConfigureAwait(false);
                    ResultRef reference = result.IsSuccess
                        ? new ResultRef(result.Value.ToString("D", System.Globalization.CultureInfo.InvariantCulture))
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

        return Guid.TryParse(text, out Guid movementId)
            ? Result.Success(movementId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }
}
