using PenguinPlank.Application.Markets;
using PenguinPlank.Contracts.Markets;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps allocation Contracts DTOs to Application requests, and Application views to responses, through explicit
/// field allowlists. The mapper is pure and performs no I/O (coding-standards §1).
/// </summary>
public static class AllocationContractMapper
{
    /// <summary>Maps a create body to the use-case request.</summary>
    /// <param name="eventId">The Event that receives the allocation.</param>
    /// <param name="contract">The request body.</param>
    /// <returns>The request. A missing variant or quantity maps to a value the use case rejects as invalid.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static CreateAllocationRequest ToRequest(System.Guid eventId, CreateAllocationContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new CreateAllocationRequest(
            eventId,
            contract.VariantId ?? System.Guid.Empty,
            contract.PieceId,
            contract.Quantity ?? 0);
    }

    /// <summary>Maps an Event's allocations read model to its response.</summary>
    /// <param name="view">The read model.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static EventAllocationsResponse ToResponse(EventAllocationsView view)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        return new EventAllocationsResponse
        {
            EventId = view.EventId,
            Variants =
            [
                .. view.Variants.Select(variant => new EventAllocationVariantResponse
                {
                    VariantId = variant.VariantId,
                    Label = variant.Label,
                    PlannedQuantity = variant.PlannedQuantity,
                    AllocatedQuantity = variant.AllocatedQuantity,
                    PackedQuantity = variant.PackedQuantity,
                    ShortageQuantity = variant.ShortageQuantity,
                }),
            ],
            Allocations =
            [
                .. view.Allocations.Select(allocation => new AllocationResponse
                {
                    AllocationId = allocation.AllocationId,
                    VariantId = allocation.VariantId,
                    PieceId = allocation.PieceId,
                    AllocatedQuantity = allocation.AllocatedQuantity,
                    FulfilledQuantity = allocation.FulfilledQuantity,
                    State = allocation.State.ToString(),
                    ETag = allocation.ETagToken,
                }),
            ],
        };
    }
}
