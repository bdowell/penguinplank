using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Application.Markets;

/// <summary>The inputs of an allocation release.</summary>
/// <param name="AllocationId">The allocation to release.</param>
/// <param name="ExpectedVersion">The raw <c>If-Match</c> value the release must match.</param>
public sealed record ReleaseAllocationRequest(Guid AllocationId, string? ExpectedVersion);

/// <summary>
/// Releases a Reserved allocation so its quantity is available to other Events (requirements 7.7, 7.8).
/// </summary>
/// <remarks>
/// The stored version is compared with the caller's token before the state is judged, so a stale caller always gets
/// <see cref="ErrorCode.StaleVersion"/> rather than a verdict about newer state. Only a Reserved allocation can be
/// released. A released or fulfilled one is refused and unchanged. Releasing sets the state only: it writes no ledger
/// entry and changes no balance, and the quantity becomes available because Available_Stock counts only Reserved
/// allocations.
/// </remarks>
public sealed class ReleaseAllocationUseCase
{
    private readonly IAllocationStore _allocationStore;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="allocationStore">The persistence boundary.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public ReleaseAllocationUseCase(IAllocationStore allocationStore, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(allocationStore);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _allocationStore = allocationStore;
        _timeProvider = timeProvider;
    }

    /// <summary>Releases an allocation.</summary>
    /// <param name="request">The allocation and the version the release must match.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new row version, or a typed failure: <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.StaleVersion"/>,
    /// or <see cref="ErrorCode.IllegalStateTransition"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<byte[]>> ReleaseAsync(
        ReleaseAllocationRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (!ETag.TryParse(request.ExpectedVersion, out byte[] expectedRowVersion))
        {
            return EventVersionFailures.Stale<byte[]>();
        }

        AllocationSnapshot? snapshot = await _allocationStore
            .GetSnapshotAsync(request.AllocationId, cancellationToken)
            .ConfigureAwait(false);
        if (snapshot is null)
        {
            return Result.Failure<byte[]>(ErrorCode.NotFound, "The allocation does not exist.");
        }

        if (!ETag.Matches(snapshot.RowVersion, expectedRowVersion))
        {
            return EventVersionFailures.Stale<byte[]>();
        }

        if (snapshot.State != AllocationState.Reserved)
        {
            return Result.Failure<byte[]>(
                ErrorCode.IllegalStateTransition,
                $"A {snapshot.State} allocation cannot be released.");
        }

        var record = new AllocationReleaseRecord
        {
            AllocationId = request.AllocationId,
            UpdatedAtUtc = _timeProvider.GetUtcNow(),
        };

        return await _allocationStore
            .SaveReleaseAsync(record, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
    }
}
