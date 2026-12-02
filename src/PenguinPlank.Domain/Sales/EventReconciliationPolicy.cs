using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Domain.Sales;

/// <summary>
/// Pure reconciliation rules for an Event Location (requirements 12.1 to 12.4).
/// </summary>
public static class EventReconciliationPolicy
{
    /// <summary>
    /// The opening quantity of every variant at an Event Location. An Event Location is created empty with its Event
    /// and receives stock only through ledger movements, so every unit it holds appears as a movement total.
    /// This keeps the expected ending quantity equal to the ledger balance (requirement 12.12).
    /// </summary>
    public const int EventLocationOpeningQuantity = 0;

    /// <summary>
    /// Calculates the expected ending quantity as the opening quantity plus the signed movement net
    /// (receipts, transfers in, restocked returns, sales, transfers out, donations, damage and corrections).
    /// </summary>
    /// <param name="opening">The opening quantity at the Event Location.</param>
    /// <param name="totals">The signed movement totals for the variant at the Event Location.</param>
    /// <returns>The expected ending quantity.</returns>
    public static int CalculateExpectedEndingQuantity(int opening, SignedMovementTotals totals)
    {
        ArgumentNullException.ThrowIfNull(totals);

        return opening + totals.Net;
    }

    /// <summary>Calculates the variance as the counted quantity minus the expected ending quantity.</summary>
    /// <param name="counted">The counted quantity.</param>
    /// <param name="expectedEndingQuantity">The expected ending quantity.</param>
    /// <returns>The signed variance; zero when the count matches.</returns>
    public static int CalculateVariance(int counted, int expectedEndingQuantity)
    {
        return counted - expectedEndingQuantity;
    }

    /// <summary>
    /// Allows an ending count or a variance resolution unless the Event is closed (<see cref="ErrorCode.EventClosed"/>)
    /// or canceled (<see cref="ErrorCode.IllegalStateTransition"/>).
    /// </summary>
    /// <param name="status">The Event status.</param>
    /// <returns>Success or a failure.</returns>
    public static Result ValidateReconcilable(EventStatus status) =>
        status switch
        {
            EventStatus.Closed => Result.Failure(ErrorCode.EventClosed, "The event is closed, so its reconciliation can no longer change."),
            EventStatus.Canceled => Result.Failure(ErrorCode.IllegalStateTransition, "A canceled event has no reconciliation."),
            _ => Result.Success(),
        };

    /// <summary>
    /// Allows an Event to close only when every variant with a nonzero variance has a resolution;
    /// otherwise fails with <see cref="ErrorCode.VarianceUnresolved"/>.
    /// </summary>
    /// <param name="perVariant">Variance and resolution presence for each variant, keyed by variant id.</param>
    /// <returns>Success or a failure.</returns>
    public static Result ValidateCloseAllowed(IReadOnlyDictionary<Guid, (int Variance, bool HasResolution)> perVariant)
    {
        ArgumentNullException.ThrowIfNull(perVariant);

        foreach ((int variance, bool hasResolution) in perVariant.Values)
        {
            if (variance != 0 && !hasResolution)
            {
                return Result.Failure(
                    ErrorCode.VarianceUnresolved,
                    "Every nonzero variance needs an Owner-approved resolution before the Event can close.");
            }
        }

        return Result.Success();
    }
}
