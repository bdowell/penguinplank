namespace PenguinPlank.Domain.Inventory;

/// <summary>
/// Classifies the ledger movements that touched one Location into the signed totals reconciliation reports
/// (requirement 12.1). The signed sum of the result equals the Location's balance computed from the ledger.
/// </summary>
public static class LocationMovementTotalsCalculator
{
    /// <summary>Builds the signed movement totals for one variant at one Location.</summary>
    /// <param name="entries">The movement quantities that entered or left the Location.</param>
    /// <returns>The totals. Inflows are positive and outflows are negative.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entries"/> is <see langword="null"/>.</exception>
    public static SignedMovementTotals Calculate(IEnumerable<LocationMovementEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        int receipts = 0;
        int transfersIn = 0;
        int restockedReturns = 0;
        int sales = 0;
        int transfersOut = 0;
        int donations = 0;
        int damage = 0;
        int corrections = 0;

        foreach (LocationMovementEntry entry in entries)
        {
            int signed = entry.IsIncoming ? entry.Quantity : -entry.Quantity;
            switch (entry.MovementType)
            {
                case MovementType.Receipt:
                    receipts += signed;
                    break;
                case MovementType.Transfer:
                    if (entry.IsIncoming)
                    {
                        transfersIn += signed;
                    }
                    else
                    {
                        transfersOut += signed;
                    }

                    break;
                case MovementType.Return:
                    restockedReturns += signed;
                    break;
                case MovementType.Sale:
                    sales += signed;
                    break;
                case MovementType.Donation:
                    donations += signed;
                    break;
                case MovementType.Damage:
                    damage += signed;
                    break;
                case MovementType.Correction:
                    corrections += signed;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(entries),
                        entry.MovementType,
                        "The movement type has no reconciliation category.");
            }
        }

        return new SignedMovementTotals(
            receipts,
            transfersIn,
            restockedReturns,
            sales,
            transfersOut,
            donations,
            damage,
            corrections);
    }
}
