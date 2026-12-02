using System.Globalization;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;

namespace PenguinPlank.Application.Sales;

/// <summary>The inputs of an Event close command.</summary>
/// <param name="EventId">The Event to close.</param>
public sealed record CloseEventRequest(Guid EventId);

/// <summary>
/// Closes an Event once every variant is counted and every nonzero variance has an Owner-approved resolution. It
/// stores the reconciliation per variant and sets the Event status to Closed (requirements 12.4, 12.6 to 12.9, 12.11).
/// </summary>
/// <remarks>
/// <para>
/// <b>Who may close.</b> An Owner may close whenever the gate passes. Staff may close only an Event with no nonzero
/// variance, so a Staff close of an Event with any nonzero variance is refused with <see cref="ErrorCode.Forbidden"/>
/// before the gate is checked.
/// </para>
/// <para>
/// <b>The gate.</b> The status must allow the Closed transition. Every variant with expected stock needs a count, and
/// <see cref="EventReconciliationPolicy.ValidateCloseAllowed"/> then refuses a nonzero variance with no resolution
/// using <see cref="ErrorCode.VarianceUnresolved"/>. A refused close leaves the Event status and every record unchanged.
/// </para>
/// <para>
/// <b>Stock.</b> Closing writes no ledger movement and changes no balance. Stock left at the Event Location stays there
/// and is listed for return or disposition, and nothing is created to cover a missing quantity.
/// </para>
/// </remarks>
public sealed class CloseEventUseCase
{
    /// <summary>The idempotency operation name of an Event close command.</summary>
    public const string CloseOperation = "CloseEvent";

    private readonly IEventReconciliationStore _store;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="store">Reads the facts and stores the closure.</param>
    /// <param name="transactionRunner">Owns the transaction around the closure.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public CloseEventUseCase(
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

    /// <summary>Closes an Event under an idempotency key.</summary>
    /// <param name="request">The Event to close.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The reconciliation identifier, or a typed failure: <see cref="ErrorCode.Validation"/>,
    /// <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.Forbidden"/>, <see cref="ErrorCode.VarianceUnresolved"/>,
    /// <see cref="ErrorCode.EventClosed"/>, <see cref="ErrorCode.IllegalStateTransition"/>,
    /// <see cref="ErrorCode.StaleVersion"/>, or <see cref="ErrorCode.IdempotencyConflict"/>. A retry with the same key
    /// and payload returns the original result.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> CloseAsync(
        CloseEventRequest request,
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

        if (request.EventId == Guid.Empty)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "An event is required.");
        }

        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(CloseOperation),
                PayloadHasher.Compute(request.EventId.ToString("D", CultureInfo.InvariantCulture)),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(workToken => CloseInTransactionAsync(request.EventId, actor, workToken), token)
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

    private async Task<Result<Guid>> CloseInTransactionAsync(Guid eventId, ActorContext actor, CancellationToken cancellationToken)
    {
        EventReconciliationFacts? facts = await _store.LockAndReadFactsAsync(eventId, cancellationToken).ConfigureAwait(false);
        if (facts is null)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The event does not exist.");
        }

        if (facts.Status == EventStatus.Closed)
        {
            return Result.Failure<Guid>(ErrorCode.EventClosed, "The event is already closed.");
        }

        Result transition = EventStatusTransitionPolicy.ValidateTransition(facts.Status, EventStatus.Closed);
        if (transition.IsFailure)
        {
            return Result.Failure<Guid>(transition.Error);
        }

        Dictionary<Guid, EventReconciliationLineEvaluation> evaluations = facts.Variants.ToDictionary(
            variant => variant.VariantId,
            EventReconciliationEvaluation.Evaluate);

        if (actor.Role != Role.Owner && evaluations.Values.Any(evaluation => evaluation.HasNonzeroVariance))
        {
            return Result.Failure<Guid>(
                ErrorCode.Forbidden,
                "Only an Owner can close an event that has a nonzero variance.");
        }

        Result gate = EventReconciliationEvaluation.ValidateGate(evaluations);
        if (gate.IsFailure)
        {
            return Result.Failure<Guid>(gate.Error);
        }

        return await _store
            .CloseEventAsync(
                new EventClosureRecord
                {
                    EventId = eventId,
                    Lines =
                    [
                        .. facts.Variants.Select(variant =>
                            EventReconciliationEvaluation.ToSnapshot(variant, evaluations[variant.VariantId])),
                    ],
                    ClosedAtUtc = _timeProvider.GetUtcNow(),
                },
                facts.RowVersion,
                cancellationToken)
            .ConfigureAwait(false);
    }
}
