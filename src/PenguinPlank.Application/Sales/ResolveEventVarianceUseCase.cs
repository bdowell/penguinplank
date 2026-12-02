using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Sales;

namespace PenguinPlank.Application.Sales;

/// <summary>The inputs of a variance resolution.</summary>
public sealed record ResolveEventVarianceRequest
{
    /// <summary>The Event being reconciled.</summary>
    public Guid EventId { get; init; }

    /// <summary>The variant whose variance is resolved.</summary>
    public Guid VariantId { get; init; }

    /// <summary>The piece corrected. Required for a serialized variant, whose correction is one piece.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The Owner's non-empty reason.</summary>
    public string? Reason { get; init; }
}

/// <summary>
/// Approves the resolution of a nonzero variance: records a Correction movement equal to the variance at the Event
/// Location, with the Owner's reason, and marks the line resolved (requirements 12.3, 12.5, 12.6, 12.11).
/// </summary>
/// <remarks>
/// <para>
/// Only an Owner may resolve. The use case reads the live variance under the Event lock, so the correction equals
/// the variance as it stands now and brings the balance exactly to the counted quantity. It never creates stock beyond
/// that signed correction (requirement 12.8). A negative correction larger than the balance is refused by the stock
/// command, which keeps the balance non-negative.
/// </para>
/// <para>
/// The movement and the stored resolution commit together, so a failure leaves neither. The movement's reason names
/// the Event and the reconciliation record, which links the correction to it.
/// </para>
/// </remarks>
public sealed class ResolveEventVarianceUseCase
{
    /// <summary>The idempotency operation name of a variance resolution.</summary>
    public const string ResolveVarianceOperation = "ResolveEventVariance";

    /// <summary>The longest resolution reason accepted. It leaves room for the movement reason prefix.</summary>
    public const int MaximumReasonLength = 500;

    private readonly IEventReconciliationStore _store;
    private readonly IStockCommandService _stockCommandService;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="store">Reads the facts and stores the resolution.</param>
    /// <param name="stockCommandService">Writes the Correction movement and balance change.</param>
    /// <param name="transactionRunner">Owns the transaction around the correction and the resolution.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public ResolveEventVarianceUseCase(
        IEventReconciliationStore store,
        IStockCommandService stockCommandService,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(stockCommandService);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _stockCommandService = stockCommandService;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
        _timeProvider = timeProvider;
    }

    /// <summary>Resolves a variance under an idempotency key.</summary>
    /// <param name="request">The resolution.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor. Only an Owner may resolve a variance.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The Correction movement identifier, or a typed failure: <see cref="ErrorCode.Forbidden"/>,
    /// <see cref="ErrorCode.Validation"/>, <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.EventClosed"/>,
    /// <see cref="ErrorCode.IllegalStateTransition"/>, <see cref="ErrorCode.InsufficientStock"/>,
    /// <see cref="ErrorCode.ArchivedRecord"/>, or <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> ResolveAsync(
        ResolveEventVarianceRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, "Only an Owner can resolve a variance.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        if (request.EventId == Guid.Empty || request.VariantId == Guid.Empty || request.PieceId == Guid.Empty)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "An event and a variant are required.");
        }

        string reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0 || reason.Length > MaximumReasonLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                $"A reason of 1 to {MaximumReasonLength} characters is required to resolve a variance.");
        }

        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(ResolveVarianceOperation),
                PayloadHasher.Compute(JsonSerializer.Serialize(new { request.EventId, request.VariantId, request.PieceId, reason })),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(workToken => ResolveInTransactionAsync(request, reason, actor, workToken), token)
                        .ConfigureAwait(false);
                    return new CommandExecution<Result<Guid>>(result, ReconciliationCommandReplay.ToReference(result));
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<Guid>(conflict);
        }

        return outcome.WasExecuted ? outcome.Value : ReconciliationCommandReplay.Replay(outcome.StoredResult);
    }

    private async Task<Result<Guid>> ResolveInTransactionAsync(
        ResolveEventVarianceRequest request,
        string reason,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        EventReconciliationFacts? facts = await _store
            .LockAndReadFactsAsync(request.EventId, cancellationToken)
            .ConfigureAwait(false);
        if (facts is null)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The event does not exist.");
        }

        Result reconcilable = EventReconciliationPolicy.ValidateReconcilable(facts.Status);
        if (reconcilable.IsFailure)
        {
            return Result.Failure<Guid>(reconcilable.Error);
        }

        VariantReconciliationFacts? variant = facts.Variants.FirstOrDefault(candidate => candidate.VariantId == request.VariantId);
        if (variant?.CountedQuantity is null || facts.ReconciliationId is not Guid reconciliationId)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "The variant needs an ending count before its variance can be resolved.");
        }

        EventReconciliationLineEvaluation evaluation = EventReconciliationEvaluation.Evaluate(variant);
        if (evaluation.IsResolved)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "The variance of this variant is already resolved.");
        }

        if (evaluation.Variance is not int variance || variance == 0)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "The variant has no variance to resolve.");
        }

        if (facts.EventLocationId is not Guid eventLocationId)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "The event has no Event Location.");
        }

        Result<Guid> movement = await _stockCommandService
            .RecordCorrectionAsync(
                new CorrectionRequest
                {
                    LocationId = eventLocationId,
                    VariantId = request.VariantId,
                    PieceId = request.PieceId,
                    SignedQuantity = variance,
                    Reason = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Event reconciliation {reconciliationId:D} variance resolution: {reason}"),
                },
                actor,
                cancellationToken)
            .ConfigureAwait(false);
        if (movement.IsFailure)
        {
            return movement;
        }

        Result stored = await _store
            .ApproveVarianceResolutionAsync(
                new VarianceResolutionRecord
                {
                    EventId = request.EventId,
                    VariantId = request.VariantId,
                    Variance = variance,
                    Reason = reason,
                    ApprovedBy = actor.UserId,
                    ApprovedAtUtc = _timeProvider.GetUtcNow(),
                },
                cancellationToken)
            .ConfigureAwait(false);
        return stored.IsFailure ? Result.Failure<Guid>(stored.Error) : movement;
    }
}
