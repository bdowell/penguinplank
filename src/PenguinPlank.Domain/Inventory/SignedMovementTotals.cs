namespace PenguinPlank.Domain.Inventory;

/// <summary>
/// Signed movement totals for one variant at one location over a period, broken down by
/// movement category. Each component is signed: positive adds stock, negative removes it.
/// </summary>
/// <param name="Receipts">Net quantity received.</param>
/// <param name="TransfersIn">Net quantity transferred in.</param>
/// <param name="RestockedReturns">Net quantity restocked from returns.</param>
/// <param name="Sales">Net quantity sold (normally negative).</param>
/// <param name="TransfersOut">Net quantity transferred out (normally negative).</param>
/// <param name="Donations">Net quantity donated (normally negative).</param>
/// <param name="Damage">Net quantity damaged (normally negative).</param>
/// <param name="Corrections">Net quantity corrected (either sign).</param>
public sealed record SignedMovementTotals(
    int Receipts,
    int TransfersIn,
    int RestockedReturns,
    int Sales,
    int TransfersOut,
    int Donations,
    int Damage,
    int Corrections)
{
    /// <summary>The totals with every component zero.</summary>
    public static SignedMovementTotals Empty { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>The signed sum of all components.</summary>
    public int Net => Receipts + TransfersIn + RestockedReturns + Sales + TransfersOut + Donations + Damage + Corrections;
}

