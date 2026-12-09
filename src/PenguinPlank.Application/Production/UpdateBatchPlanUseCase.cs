using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>The plan of a batch that can change after it starts: the Event it is prepared for and its deadline.</summary>
/// <param name="EventId">The Event a stock batch is prepared for, or <see langword="null"/> to remove the link.</param>
/// <param name="TargetDate">The production deadline, or <see langword="null"/> to follow the linked Event's date.</param>
public sealed record UpdateBatchPlanRequest(Guid? EventId, DateOnly? TargetDate);

/// <summary>What the plan change needs to know about a batch.</summary>
/// <param name="BatchId">The batch.</param>
/// <param name="Status">The batch status.</param>
/// <param name="HasSourceOrder">Whether the batch is made for a customer order.</param>
public sealed record BatchPlanFacts(Guid BatchId, string? Status, bool HasSourceOrder);

/// <summary>Reads and saves a batch's plan. The store makes no business decision.</summary>
public interface IBatchPlanStore
{
    /// <summary>Reads the batch.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The batch, or <see langword="null"/> when it does not exist.</returns>
    Task<BatchPlanFacts?> GetAsync(Guid batchId, CancellationToken cancellationToken);

    /// <summary>Reads an Event.</summary>
    /// <param name="eventId">The Event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Event, or <see langword="null"/> when it does not exist.</returns>
    Task<BatchEventFacts?> GetEventAsync(Guid eventId, CancellationToken cancellationToken);

    /// <summary>Saves the plan when the batch still has the version the caller read.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="eTag">The batch version the caller read.</param>
    /// <param name="eventId">The Event, or <see langword="null"/>.</param>
    /// <param name="targetDate">The target date as a local calendar date.</param>
    /// <param name="targetDateFromEvent">Whether the target is the Event's date.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a stale-version failure.</returns>
    Task<Result> SaveAsync(Guid batchId, string eTag, Guid? eventId, DateOnly targetDate, bool targetDateFromEvent, CancellationToken cancellationToken);
}

/// <summary>
/// Changes the Event a stock batch is prepared for and its production deadline. A customer-order batch keeps its order and
/// cannot be linked to an Event. Without an entered deadline the Event's date is used and marked as such.
/// </summary>
public sealed class UpdateBatchPlanUseCase
{
    private readonly IBatchPlanStore _store;

    /// <summary>Creates the use case.</summary>
    /// <param name="store">The persistence boundary.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="store"/> is <see langword="null"/>.</exception>
    public UpdateBatchPlanUseCase(IBatchPlanStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Updates the plan.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="request">The new plan.</param>
    /// <param name="eTag">The batch version the caller read.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a typed failure.</returns>
    public async Task<Result> UpdateAsync(Guid batchId, UpdateBatchPlanRequest request, string? eTag, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only an Owner can change a batch's event or deadline.");
        }

        if (string.IsNullOrWhiteSpace(eTag))
        {
            return Result.Failure(ErrorCode.Validation, "The If-Match header is required.");
        }

        BatchPlanFacts? batch = await _store.GetAsync(batchId, cancellationToken).ConfigureAwait(false);
        if (batch is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The batch does not exist.");
        }

        if (!BatchSourceOrderPolicy.IsInProgress(batch.Status))
        {
            return Result.Failure(ErrorCode.IllegalStateTransition, "The batch is completed or canceled, so its plan cannot change.");
        }

        BatchEventFacts? facts = null;
        if (request.EventId is Guid eventId)
        {
            facts = await _store.GetEventAsync(eventId, cancellationToken).ConfigureAwait(false);
            Result link = BatchEventPolicy.CanLink(facts, batch.HasSourceOrder);
            if (link.IsFailure)
            {
                return link;
            }
        }

        if (BatchEventPolicy.ResolveTarget(request.TargetDate, facts) is not { } target)
        {
            return Result.Failure(ErrorCode.Validation, "Enter a target date, or link the batch to an event to use the event date.");
        }

        return await _store
            .SaveAsync(batchId, eTag, request.EventId, target.Target, target.FromEvent, cancellationToken)
            .ConfigureAwait(false);
    }
}
