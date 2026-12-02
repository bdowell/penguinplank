using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Domain.Sales;

/// <summary>
/// Decides whether the pieces of a return request fit together: the Location a disposition may name, the reason it
/// needs, the refund amount, and the state a serialized piece must be in (requirements 10.1, 10.3 to 10.6).
/// </summary>
/// <remarks>All functions are pure. Whether a Location or a sale line exists is decided by the caller from stored facts.</remarks>
public static class ReturnRequestPolicy
{
    /// <summary>The longest reason text accepted, matching the movement and return line reason columns.</summary>
    public const int MaximumReasonLength = 1000;

    /// <summary>
    /// Checks that the Location and reason suit the disposition. A Restock names the Workshop or Event Location it
    /// goes to. A Quarantine uses the Quarantine Location, and a Scrap touches no Location, so neither accepts one. A
    /// Scrap needs a non-blank reason.
    /// </summary>
    /// <param name="disposition">The disposition.</param>
    /// <param name="selectedLocationId">The Location the caller selected, or <see langword="null"/>.</param>
    /// <param name="reason">The optional reason text.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateSelection(ReturnDisposition disposition, Guid? selectedLocationId, string? reason)
    {
        if (reason is not null && reason.Trim().Length > MaximumReasonLength)
        {
            return Result.Failure(ErrorCode.Validation, $"A reason can be at most {MaximumReasonLength} characters.");
        }

        switch (disposition)
        {
            case ReturnDisposition.Restock:
                return selectedLocationId is null || selectedLocationId == Guid.Empty
                    ? Result.Failure(ErrorCode.Validation, "A restocked return needs the Workshop or Event Location it goes to.")
                    : Result.Success();
            case ReturnDisposition.Quarantine:
                return selectedLocationId is null
                    ? Result.Success()
                    : Result.Failure(ErrorCode.Validation, "A quarantined return always goes to the Quarantine Location.");
            case ReturnDisposition.Scrap:
                if (selectedLocationId is not null)
                {
                    return Result.Failure(ErrorCode.Validation, "A scrapped return does not go to a Location.");
                }

                return string.IsNullOrWhiteSpace(reason)
                    ? Result.Failure(ErrorCode.Validation, "A scrapped return needs a reason.")
                    : Result.Success();
            default:
                return Result.Failure(ErrorCode.Validation, "The return disposition is not valid.");
        }
    }

    /// <summary>Checks that a Restock goes back to a Workshop or Event Location, never to Quarantine.</summary>
    /// <param name="locationType">The type of the selected Location.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateRestockLocation(LocationType locationType) =>
        locationType is LocationType.Workshop or LocationType.Event
            ? Result.Success()
            : Result.Failure(ErrorCode.Validation, "A restocked return goes to the Workshop or an Event Location.");

    /// <summary>Checks the refund amount and rounds it to whole cents.</summary>
    /// <param name="refundAmount">The refund in USD, or <see langword="null"/> when missing.</param>
    /// <returns>The rounded refund, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result<decimal> NormalizeRefund(decimal? refundAmount)
    {
        if (refundAmount is not decimal refund)
        {
            return Result.Failure<decimal>(ErrorCode.Validation, "A refund amount is required. Send 0 for none.");
        }

        if (refund < 0m)
        {
            return Result.Failure<decimal>(ErrorCode.Validation, "A refund amount must not be negative.");
        }

        return refund > SaleTotalsCalculator.MaximumAmount
            ? Result.Failure<decimal>(ErrorCode.Validation, "The refund amount is larger than allowed.")
            : Result.Success(SaleMoneyRounding.RoundToCents(refund));
    }

    /// <summary>
    /// Checks that a serialized piece being returned is still Sold. A piece that is not Sold was never sold, or its sale
    /// has already ended, so there is nothing to return.
    /// </summary>
    /// <param name="currentDisposition">The piece's current sale disposition.</param>
    /// <returns>Success, or <see cref="ErrorCode.SerializedPieceUnavailable"/>.</returns>
    public static Result ValidatePieceIsSold(SaleDisposition currentDisposition) =>
        currentDisposition == SaleDisposition.Sold
            ? Result.Success()
            : Result.Failure(ErrorCode.SerializedPieceUnavailable, "The serialized piece is not currently sold.");
}
