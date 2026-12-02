using PenguinPlank.Application.Sales;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps reconciliation Contracts DTOs to Application requests, and the Application view to its response, through an
/// explicit field allowlist. The mapper is pure and performs no I/O (coding-standards §1).
/// </summary>
public static class EventReconciliationContractMapper
{
    /// <summary>Maps an ending count body to the use-case request.</summary>
    /// <param name="eventId">The Event from the route.</param>
    /// <param name="contract">The request body.</param>
    /// <returns>The request. A missing field maps to a value the use case rejects as invalid.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static RecordEventCountRequest ToRequest(System.Guid eventId, EventCountContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new RecordEventCountRequest
        {
            EventId = eventId,
            VariantId = contract.VariantId ?? System.Guid.Empty,
            CountedQuantity = contract.CountedQuantity,
        };
    }

    /// <summary>Maps a resolve-variance body to the use-case request.</summary>
    /// <param name="eventId">The Event from the route.</param>
    /// <param name="contract">The request body.</param>
    /// <returns>The request. A missing field maps to a value the use case rejects as invalid.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static ResolveEventVarianceRequest ToRequest(System.Guid eventId, ResolveVarianceContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new ResolveEventVarianceRequest
        {
            EventId = eventId,
            VariantId = contract.VariantId ?? System.Guid.Empty,
            PieceId = contract.PieceId,
            Reason = contract.Reason,
        };
    }

    /// <summary>Maps the reconciliation view to its response.</summary>
    /// <param name="view">The view.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static EventReconciliationResponse ToResponse(EventReconciliationView view)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        return new EventReconciliationResponse
        {
            EventId = view.EventId,
            Status = EventStatusNames.ToStored(view.Status),
            ReconciliationId = view.ReconciliationId,
            CanClose = view.CanClose,
            Lines =
            [
                .. view.Lines.Select(line => new EventReconciliationLineResponse
                {
                    VariantId = line.VariantId,
                    Label = line.Label,
                    OpeningQuantity = line.OpeningQuantity,
                    Receipts = line.Receipts,
                    TransfersIn = line.TransfersIn,
                    RestockedReturns = line.RestockedReturns,
                    Sales = line.Sales,
                    TransfersOut = line.TransfersOut,
                    Donations = line.Donations,
                    Damage = line.Damage,
                    Corrections = line.Corrections,
                    ExpectedEndingQuantity = line.ExpectedEndingQuantity,
                    CountedQuantity = line.CountedQuantity,
                    Variance = line.Variance,
                    IsResolved = line.IsResolved,
                    RequiresCount = line.RequiresCount,
                    ResolutionReason = line.ResolutionReason,
                }),
            ],
            RemainingStock =
            [
                .. view.RemainingStock.Select(stock => new EventRemainingStockResponse
                {
                    VariantId = stock.VariantId,
                    Label = stock.Label,
                    Quantity = stock.Quantity,
                    PieceIds = stock.PieceIds,
                }),
            ],
        };
    }
}
