using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Markets;
using PenguinPlank.Contracts.Markets;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps pack, check, return-stock and cancel Contracts DTOs to Application requests, and Application outcomes to
/// responses, through explicit field allowlists. The mapper is pure and performs no I/O (coding-standards §1).
/// </summary>
public static class EventStockContractMapper
{
    /// <summary>Maps a pack body to the use-case request.</summary>
    /// <param name="itemId">The packing line to pack.</param>
    /// <param name="contract">The request body.</param>
    /// <returns>The request. A missing quantity maps to a value the use case rejects as invalid.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static PackItemRequest ToRequest(System.Guid itemId, PackItemContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new PackItemRequest(itemId, contract.Quantity ?? 0, contract.PieceIds ?? []);
    }

    /// <summary>Maps a return-stock body to the use-case request.</summary>
    /// <param name="eventId">The Event whose stock comes back.</param>
    /// <param name="contract">The request body.</param>
    /// <returns>The request. A missing field maps to a value the use case rejects as invalid.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static ReturnEventStockRequest ToRequest(System.Guid eventId, ReturnStockContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new ReturnEventStockRequest(
            eventId,
            [
                .. (contract.Lines ?? []).Select(line => new StockLineRequest
                {
                    VariantId = line?.VariantId ?? System.Guid.Empty,
                    PieceId = line?.PieceId,
                    Quantity = line?.Quantity ?? 0,
                }),
            ]);
    }

    /// <summary>Maps a cancellation outcome to its response.</summary>
    /// <param name="eventId">The Event the command addressed.</param>
    /// <param name="outcome">The outcome.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="outcome"/> is <see langword="null"/>.</exception>
    public static CancelEventResponse ToResponse(System.Guid eventId, EventCancellationOutcome outcome)
    {
        System.ArgumentNullException.ThrowIfNull(outcome);

        return new CancelEventResponse
        {
            EventId = eventId,
            IsCanceled = outcome.IsCanceled,
            StockToReturn =
            [
                .. outcome.StockToReturn.Select(line => new StockToReturnResponse
                {
                    VariantId = line.VariantId,
                    Label = line.Label,
                    Quantity = line.Quantity,
                    PieceIds = line.PieceIds,
                }),
            ],
        };
    }
}
