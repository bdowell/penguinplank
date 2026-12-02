using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Sales;

/// <summary>
/// Builds an Event's reconciliation view: each variant's opening quantity, movement totals, expected ending quantity,
/// count, and variance, plus the stock still held at the Event Location (requirements 12.1, 12.9, 12.12, 12.14).
/// </summary>
/// <remarks>
/// The view is read-only and has no cost or profit field, so Staff and Owner receive the same shape. An open Event
/// reports figures computed from the ledger now. A closed Event reports the record stored at closing, while the
/// remaining stock always reports the Event Location's current balances.
/// </remarks>
public sealed class GetEventReconciliationUseCase
{
    private readonly IEventReconciliationStore _store;
    private readonly IEventStockStore _eventStockStore;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="store">Reads the reconciliation facts.</param>
    /// <param name="eventStockStore">Lists the stock held at the Event Location.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public GetEventReconciliationUseCase(IEventReconciliationStore store, IEventStockStore eventStockStore)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(eventStockStore);

        _store = store;
        _eventStockStore = eventStockStore;
    }

    /// <summary>Gets an Event's reconciliation.</summary>
    /// <param name="eventId">The Event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The view, or <see cref="ErrorCode.NotFound"/> when the Event does not exist.</returns>
    public async Task<Result<EventReconciliationView>> GetAsync(Guid eventId, CancellationToken cancellationToken)
    {
        if (eventId == Guid.Empty)
        {
            return Result.Failure<EventReconciliationView>(ErrorCode.Validation, "An event is required.");
        }

        EventReconciliationFacts? facts = await _store.PreviewAsync(eventId, cancellationToken).ConfigureAwait(false);
        if (facts is null)
        {
            return Result.Failure<EventReconciliationView>(ErrorCode.NotFound, "The event does not exist.");
        }

        IReadOnlyList<EventStockLine> remaining = facts.EventLocationId is Guid eventLocationId
            ? await _eventStockStore.ListStockAsync(eventLocationId, cancellationToken).ConfigureAwait(false)
            : [];
        return Result.Success(EventReconciliationEvaluation.ToView(facts, remaining));
    }
}
