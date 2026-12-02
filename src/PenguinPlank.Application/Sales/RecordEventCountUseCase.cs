using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;

namespace PenguinPlank.Application.Sales;

/// <summary>The inputs of an ending count.</summary>
public sealed record RecordEventCountRequest
{
    /// <summary>The Event being reconciled.</summary>
    public Guid EventId { get; init; }

    /// <summary>The variant counted.</summary>
    public Guid VariantId { get; init; }

    /// <summary>The counted whole-unit quantity. Zero is a valid count.</summary>
    public int? CountedQuantity { get; init; }
}

/// <summary>
/// Records the ending count of one variant at an Event Location and calculates its variance as counted minus expected
/// (requirements 12.1, 12.2, 12.11).
/// </summary>
/// <remarks>
/// <para>
/// Staff and Owner may count. The store locks the Event row, so a count queues behind a competing count, resolution, or
/// closure and reads the ledger as it stands. The line stores the values the count saw. A new count replaces the earlier
/// count of the variant and clears its resolution, because the Owner approved a resolution for a different count.
/// </para>
/// <para>
/// A count never writes a ledger movement or changes a balance. A closed or canceled Event rejects it.
/// </para>
/// </remarks>
public sealed class RecordEventCountUseCase
{
    /// <summary>The idempotency operation name of an ending count.</summary>
    public const string RecordCountOperation = "RecordEventCount";

    private readonly IEventReconciliationStore _store;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="store">Reads the facts and stores the count.</param>
    /// <param name="transactionRunner">Owns the transaction around the count.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public RecordEventCountUseCase(
        IEventReconciliationStore store,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
        _timeProvider = timeProvider;
    }

    /// <summary>Records an ending count under an idempotency key.</summary>
    /// <param name="request">The count.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The reconciliation identifier, or a typed failure: <see cref="ErrorCode.Validation"/>,
    /// <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.EventClosed"/>, <see cref="ErrorCode.IllegalStateTransition"/>,
    /// or <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> RecordAsync(
        RecordEventCountRequest request,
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

        if (request.EventId == Guid.Empty || request.VariantId == Guid.Empty)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "An event and a variant are required.");
        }

        if (request.CountedQuantity is not int counted || counted < 0)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "The counted quantity must be a whole number of zero or more.");
        }

        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(RecordCountOperation),
                PayloadHasher.Compute(JsonSerializer.Serialize(new { request.EventId, request.VariantId, counted })),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(workToken => CountAsync(request, counted, workToken), token)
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

    private async Task<Result<Guid>> CountAsync(RecordEventCountRequest request, int counted, CancellationToken cancellationToken)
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

        // A variant with no ledger activity here has nothing expected, so a count of it reports a surplus.
        VariantReconciliationFacts variant = facts.Variants.FirstOrDefault(candidate => candidate.VariantId == request.VariantId)
            ?? new VariantReconciliationFacts(
                request.VariantId,
                null,
                EventReconciliationPolicy.EventLocationOpeningQuantity,
                SignedMovementTotals.Empty,
                null,
                null,
                null,
                null);

        EventReconciliationLineEvaluation counting = EventReconciliationLineEvaluator.Evaluate(
            variant.OpeningQuantity,
            variant.Totals,
            counted,
            null);
        ReconciliationLineSnapshot line = EventReconciliationEvaluation.ToSnapshot(variant, counting);

        return await _store
            .RecordCountAsync(
                new RecordedCount { EventId = request.EventId, Line = line, RecordedAtUtc = _timeProvider.GetUtcNow() },
                cancellationToken)
            .ConfigureAwait(false);
    }
}
