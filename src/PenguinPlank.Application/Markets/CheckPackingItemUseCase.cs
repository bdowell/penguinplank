using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>The inputs of a checklist command.</summary>
/// <param name="ItemId">The packing line to check or uncheck.</param>
/// <param name="ExpectedVersion">The raw <c>If-Match</c> value the change must match.</param>
/// <param name="IsChecked">The new checklist state.</param>
/// <param name="PackedQuantity">The packed quantity to record on a Consumable line, or <see langword="null"/> for none.</param>
public sealed record CheckPackingItemRequest(Guid ItemId, string? ExpectedVersion, bool IsChecked, int? PackedQuantity);

/// <summary>
/// Records the checklist state of a packing line (requirements 8.1, 8.5, 8.6).
/// </summary>
/// <remarks>
/// A checklist command records state on the line only. This use case has no dependency on the stock command service
/// and the store has no access to the ledger or to balances, so checking a box can never move stock. A Consumable line
/// also records its packed quantity. The stored version is compared with the caller's token before anything else is
/// judged, so a stale caller always gets <see cref="ErrorCode.StaleVersion"/>.
/// </remarks>
public sealed class CheckPackingItemUseCase
{
    private readonly IPackingStore _packingStore;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="packingStore">The persistence boundary.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public CheckPackingItemUseCase(IPackingStore packingStore, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(packingStore);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _packingStore = packingStore;
        _timeProvider = timeProvider;
    }

    /// <summary>Records a checklist state.</summary>
    /// <param name="request">The line, the new state and the version the change must match.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new row version, or a typed failure: <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.StaleVersion"/>,
    /// or <see cref="ErrorCode.Validation"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<byte[]>> CheckAsync(
        CheckPackingItemRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (!ETag.TryParse(request.ExpectedVersion, out byte[] expectedRowVersion))
        {
            return EventVersionFailures.Stale<byte[]>();
        }

        PackingItemSnapshot? snapshot = await _packingStore
            .GetItemSnapshotAsync(request.ItemId, cancellationToken)
            .ConfigureAwait(false);
        if (snapshot is null)
        {
            return Result.Failure<byte[]>(ErrorCode.NotFound, "The packing item does not exist.");
        }

        if (!ETag.Matches(snapshot.RowVersion, expectedRowVersion))
        {
            return EventVersionFailures.Stale<byte[]>();
        }

        Result allowed = PackingCheckPolicy.Validate(snapshot.Kind, request.PackedQuantity);
        if (allowed.IsFailure)
        {
            return Result.Failure<byte[]>(allowed.Error);
        }

        var record = new PackingCheckRecord
        {
            ItemId = request.ItemId,
            IsChecked = request.IsChecked,
            PackedQuantity = request.PackedQuantity,
            UpdatedAtUtc = _timeProvider.GetUtcNow(),
        };

        return await _packingStore
            .SaveCheckAsync(record, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
    }
}
