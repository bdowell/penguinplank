using System.Text;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>The inputs of a cancel command.</summary>
/// <param name="EventId">The Event to cancel.</param>
public sealed record CancelEventRequest(Guid EventId);

/// <summary>The result of a cancel command.</summary>
/// <param name="IsCanceled">
/// Whether the Event reached its final Canceled status. It is <see langword="false"/> while stock remains at the Event
/// Location.
/// </param>
/// <param name="StockToReturn">The stock still held at the Event Location, which must be returned first.</param>
/// <param name="RowVersion">The Event's new row version when it was canceled, otherwise <see langword="null"/>.</param>
public sealed record EventCancellationOutcome(bool IsCanceled, IReadOnlyList<EventStockLine> StockToReturn, byte[]? RowVersion);

/// <summary>
/// Cancels an Event: releases its unfulfilled allocations, leaves the Event Location balance unchanged, and reaches
/// the final Canceled status only once no stock remains at the Event Location (requirements 8.9, 8.10).
/// </summary>
/// <remarks>
/// <para>
/// <b>Release first.</b> Every Reserved allocation of the Event is released, so its quantity is available to other
/// Events at once. That release stays in force even when the Event cannot yet be finalized, because a canceled plan no
/// longer needs the stock. The release writes no ledger entry and changes no balance.
/// </para>
/// <para>
/// <b>Stock must come back first.</b> When stock remains at the Event Location, the Event keeps its current status and
/// the outcome lists the quantities still to return, so the stock goes back through explicit return-stock commands
/// and the cancel is then repeated. A cancel with nothing left to return sets the Canceled status. The status
/// transition rules of <see cref="EventStatusTransitionPolicy"/> apply, so a closed or already canceled Event is refused.
/// </para>
/// <para>
/// <b>One path.</b> <see cref="ChangeEventStatusUseCase"/> routes a request for the Canceled status here, so the
/// status endpoint cannot bypass these rules.
/// </para>
/// </remarks>
public sealed class CancelEventUseCase
{
    /// <summary>The idempotency operation name of a cancel command.</summary>
    public const string CancelOperation = "CancelEvent";

    private const string RejectedPrefix = "rejected:";
    private const string CanceledReference = "canceled";
    private const string PendingReference = "pending";

    private readonly IEventStore _eventStore;
    private readonly IEventStockStore _eventStockStore;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="eventStore">Persists the Canceled status.</param>
    /// <param name="eventStockStore">Releases allocations and reads the stock held at the Event Location.</param>
    /// <param name="transactionRunner">Owns the transaction around the release and the status change.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public CancelEventUseCase(
        IEventStore eventStore,
        IEventStockStore eventStockStore,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(eventStore);
        ArgumentNullException.ThrowIfNull(eventStockStore);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _eventStore = eventStore;
        _eventStockStore = eventStockStore;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
        _timeProvider = timeProvider;
    }

    /// <summary>Cancels an Event under an idempotency key.</summary>
    /// <param name="request">The Event to cancel.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The outcome, or a typed failure: <see cref="ErrorCode.Validation"/>, <see cref="ErrorCode.NotFound"/>,
    /// <see cref="ErrorCode.IllegalStateTransition"/>, <see cref="ErrorCode.StaleVersion"/>, or
    /// <see cref="ErrorCode.IdempotencyConflict"/>. A retry with the same key and payload returns the original result;
    /// for an Event that was left pending, the stock still to return is read again.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<EventCancellationOutcome>> CancelAsync(
        CancelEventRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<EventCancellationOutcome>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        if (request.EventId == Guid.Empty)
        {
            return Result.Failure<EventCancellationOutcome>(ErrorCode.Validation, "An event is required.");
        }

        IdempotencyPipelineResult<Result<EventCancellationOutcome>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(CancelOperation),
                PayloadHasher.Compute(request.EventId.ToString("D", System.Globalization.CultureInfo.InvariantCulture)),
                async token =>
                {
                    Result<EventCancellationOutcome> result = await CancelCoreAsync(request.EventId, null, token).ConfigureAwait(false);
                    ResultRef reference = result.IsFailure
                        ? new ResultRef(RejectedPrefix + result.Error.Code)
                        : new ResultRef(result.Value.IsCanceled ? CanceledReference : PendingReference);
                    return new CommandExecution<Result<EventCancellationOutcome>>(result, reference);
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<EventCancellationOutcome>(conflict);
        }

        return outcome.WasExecuted
            ? outcome.Value
            : await ReplayAsync(request.EventId, outcome.StoredResult, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Cancels an Event for a status change, requiring the stored row version to equal the caller's token. It is the
    /// only way a status change reaches Canceled.
    /// </summary>
    /// <param name="eventId">The Event to cancel.</param>
    /// <param name="expectedRowVersion">The decoded <c>If-Match</c> token.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new row version when the Event reached Canceled, or a typed failure. While stock remains at the Event
    /// Location the failure is <see cref="ErrorCode.IllegalStateTransition"/> and lists the quantities to return.
    /// </returns>
    public async Task<Result<byte[]>> CancelForStatusChangeAsync(
        Guid eventId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        Result<EventCancellationOutcome> result = await CancelCoreAsync(eventId, expectedRowVersion, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            return Result.Failure<byte[]>(result.Error);
        }

        return result.Value.IsCanceled && result.Value.RowVersion is { } rowVersion
            ? Result.Success(rowVersion)
            : Result.Failure<byte[]>(ErrorCode.IllegalStateTransition, DescribeStockToReturn(result.Value.StockToReturn));
    }

    private static string DescribeStockToReturn(IReadOnlyList<EventStockLine> stock)
    {
        var message = new StringBuilder(
            "The event's allocations were released, but it still holds stock. Return it with return-stock commands, then cancel again. Still to return: ");
        message.AppendJoin(
            "; ",
            stock.Select(line => string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{line.Quantity} x {line.Label ?? line.VariantId.ToString("D", System.Globalization.CultureInfo.InvariantCulture)}")));
        message.Append('.');
        return message.ToString();
    }

    private Task<Result<EventCancellationOutcome>> CancelCoreAsync(
        Guid eventId,
        byte[]? expectedRowVersion,
        CancellationToken cancellationToken) =>
        _transactionRunner.RunAsync(token => ReleaseAndFinalizeAsync(eventId, expectedRowVersion, token), cancellationToken);

    private async Task<Result<EventCancellationOutcome>> ReleaseAndFinalizeAsync(
        Guid eventId,
        byte[]? expectedRowVersion,
        CancellationToken cancellationToken)
    {
        EventStockContext? context = await _eventStockStore.GetContextAsync(eventId, cancellationToken).ConfigureAwait(false);
        if (context is null)
        {
            return Result.Failure<EventCancellationOutcome>(ErrorCode.NotFound, "The event does not exist.");
        }

        if (expectedRowVersion is not null && !ETag.Matches(context.RowVersion, expectedRowVersion))
        {
            return EventVersionFailures.Stale<EventCancellationOutcome>();
        }

        Result transition = EventStatusTransitionPolicy.ValidateTransition(context.Status, EventStatus.Canceled);
        if (transition.IsFailure)
        {
            return Result.Failure<EventCancellationOutcome>(transition.Error);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Result<int> released = await _eventStockStore
            .ReleaseUnfulfilledAllocationsAsync(eventId, now, cancellationToken)
            .ConfigureAwait(false);
        if (released.IsFailure)
        {
            return Result.Failure<EventCancellationOutcome>(released.Error);
        }

        IReadOnlyList<EventStockLine> stock = context.EventLocationId is Guid eventLocationId
            ? await _eventStockStore.ListStockAsync(eventLocationId, cancellationToken).ConfigureAwait(false)
            : [];
        if (stock.Count > 0)
        {
            return Result.Success(new EventCancellationOutcome(false, stock, null));
        }

        var change = new EventStatusChangeRecord { EventId = eventId, Status = EventStatus.Canceled, UpdatedAtUtc = now };
        Result<byte[]> saved = await _eventStore
            .SaveStatusAsync(change, expectedRowVersion ?? context.RowVersion, cancellationToken)
            .ConfigureAwait(false);
        return saved.IsFailure
            ? Result.Failure<EventCancellationOutcome>(saved.Error)
            : Result.Success(new EventCancellationOutcome(true, [], saved.Value));
    }

    private async Task<Result<EventCancellationOutcome>> ReplayAsync(
        Guid eventId,
        ResultRef? stored,
        CancellationToken cancellationToken)
    {
        string text = stored?.Value ?? string.Empty;
        if (text.StartsWith(RejectedPrefix, StringComparison.Ordinal))
        {
            ErrorCode code = Enum.TryParse(text[RejectedPrefix.Length..], out ErrorCode parsed) && parsed != ErrorCode.None
                ? parsed
                : ErrorCode.Validation;
            return Result.Failure<EventCancellationOutcome>(code, "The original request was refused.");
        }

        if (text == CanceledReference)
        {
            return Result.Success(new EventCancellationOutcome(true, [], null));
        }

        if (text != PendingReference)
        {
            return Result.Failure<EventCancellationOutcome>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
        }

        // The original result listed the stock then still to return. The list is read again, so a retry reports
        // what is outstanding now.
        EventStockContext? context = await _eventStockStore.GetContextAsync(eventId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<EventStockLine> stock = context?.EventLocationId is Guid eventLocationId
            ? await _eventStockStore.ListStockAsync(eventLocationId, cancellationToken).ConfigureAwait(false)
            : [];
        return Result.Success(new EventCancellationOutcome(context?.Status == EventStatus.Canceled, stock, null));
    }
}
