using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Sales;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps sale Contracts DTOs to Application requests, and Application views to responses, through explicit field
/// allowlists. The mapper is pure and performs no I/O (coding-standards Â§1).
/// </summary>
public static class SaleContractMapper
{
    /// <summary>Maps a record-sale body to the use-case request.</summary>
    /// <param name="contract">The request body.</param>
    /// <param name="businessZone">The zone in which the local sale date is anchored.</param>
    /// <returns>The request. A missing field maps to a value the use case rejects as invalid.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static RecordSaleRequest ToRequest(SaleContract contract, System.TimeZoneInfo businessZone)
    {
        System.ArgumentNullException.ThrowIfNull(contract);
        System.ArgumentNullException.ThrowIfNull(businessZone);

        return new RecordSaleRequest
        {
            SaleDate = contract.SaleDate is System.DateOnly saleDate
                ? LocalDateConverter.ToStoredValue(saleDate, businessZone)
                : default,
            Channel = contract.Channel,
            EventId = contract.EventId,
            LocationId = contract.LocationId,
            ExternalReference = contract.ExternalReference,
            ContactId = contract.ContactId,
            PaymentMethod = contract.PaymentMethod,
            Lines =
            [
                .. (contract.Lines ?? []).Select(line => new SaleLineRequest
                {
                    VariantId = line?.VariantId ?? System.Guid.Empty,
                    PieceId = line?.PieceId,
                    Quantity = line?.Quantity ?? 0,
                    UnitPrice = line?.UnitPrice,
                    LineDiscount = line?.LineDiscount,
                    Tax = line?.Tax,
                }),
            ],
        };
    }

    /// <summary>Maps a record-return body to the use-case request.</summary>
    /// <param name="saleId">The sale from the route.</param>
    /// <param name="contract">The request body.</param>
    /// <returns>The request. A missing field maps to a value the use case rejects as invalid.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static RecordReturnRequest ToRequest(System.Guid saleId, SaleReturnContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new RecordReturnRequest
        {
            SaleId = saleId,
            SaleLineId = contract.SaleLineId,
            Quantity = contract.Quantity,
            RefundAmount = contract.RefundAmount,
            Disposition = contract.Disposition,
            LocationId = contract.LocationId,
            Reason = contract.Reason,
        };
    }

    /// <summary>Maps a return read model to its response. The view carries no cost, so every role sees the same fields.</summary>
    /// <param name="view">The read model.</param>
    /// <param name="businessZone">The zone in which the stored return date is shown as a local date.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static SaleReturnResponse ToResponse(SaleReturnView view, System.TimeZoneInfo businessZone)
    {
        System.ArgumentNullException.ThrowIfNull(view);
        System.ArgumentNullException.ThrowIfNull(businessZone);

        return new SaleReturnResponse
        {
            ReturnId = view.ReturnId,
            SaleId = view.SaleId,
            SaleLineId = view.SaleLineId,
            ReturnDate = LocalDateConverter.ToLocalDate(view.ReturnDate, businessZone),
            Quantity = view.Quantity,
            RefundAmount = view.RefundAmount,
            Disposition = view.Disposition,
            LocationId = view.LocationId,
            Reason = view.Reason,
            MovementId = view.MovementId,
            CreatedAtUtc = view.CreatedAtUtc,
        };
    }

    /// <summary>Maps a reversal read model to its response. The view carries no cost.</summary>
    /// <param name="view">The read model.</param>
    /// <param name="businessZone">The zone in which the stored reversal date is shown as a local date.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static SaleReversalResponse ToResponse(SaleReversalView view, System.TimeZoneInfo businessZone)
    {
        System.ArgumentNullException.ThrowIfNull(view);
        System.ArgumentNullException.ThrowIfNull(businessZone);

        return new SaleReversalResponse
        {
            ReversalId = view.ReversalId,
            SaleId = view.OriginalSaleId,
            ReversalDate = LocalDateConverter.ToLocalDate(view.ReversalDate, businessZone),
            Amount = view.Amount,
            LocationId = view.LocationId,
            Reason = view.Reason,
            MovementId = view.MovementId,
            CreatedAtUtc = view.CreatedAtUtc,
            Lines =
            [
                .. view.Lines.Select(line => new SaleReversalLineResponse
                {
                    VariantId = line.VariantId,
                    PieceId = line.PieceId,
                    Quantity = line.Quantity,
                }),
            ],
        };
    }

    /// <summary>
    /// Maps a sale read model to its response for the actor's role. The cost fields are copied only for an Owner, so a
    /// Staff response never carries them even if the view did (requirement 9.14).
    /// </summary>
    /// <param name="view">The read model.</param>
    /// <param name="role">The role of the requesting actor.</param>
    /// <param name="businessZone">The zone in which the stored sale date is shown as a local date.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static SaleResponse ToResponse(SaleView view, Role role, System.TimeZoneInfo businessZone)
    {
        System.ArgumentNullException.ThrowIfNull(view);
        System.ArgumentNullException.ThrowIfNull(businessZone);

        bool includeCost = StaffFieldExclusionPolicy.CanViewOwnerFields(role);
        return new SaleResponse
        {
            SaleId = view.SaleId,
            Channel = view.Channel,
            EventId = view.EventId,
            LocationId = view.LocationId,
            ExternalReference = view.ExternalReference,
            ContactId = view.ContactId,
            SaleDate = LocalDateConverter.ToLocalDate(view.SaleDate, businessZone),
            Subtotal = view.Subtotal,
            DiscountTotal = view.DiscountTotal,
            TaxTotal = view.TaxTotal,
            FeeTotal = view.FeeTotal,
            GrandTotal = view.GrandTotal,
            PaymentMethod = view.PaymentMethod,
            MovementId = view.MovementId,
            CostSnapshot = includeCost ? view.CostSnapshot : null,
            CreatedAtUtc = view.CreatedAtUtc,
            Lines =
            [
                .. view.Lines.Select(line => new SaleLineResponse
                {
                    SaleLineId = line.SaleLineId,
                    VariantId = line.VariantId,
                    PieceId = line.PieceId,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    LineDiscount = line.LineDiscount,
                    CostSnapshot = includeCost ? line.CostSnapshot : null,
                }),
            ],
        };
    }
}
