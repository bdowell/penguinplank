namespace PenguinPlank.Web.Stock;

/// <summary>Decides whether the Balances table shows the Unit cost and Total cost columns (requirement 2.7).</summary>
public static class BalanceCostColumns
{
    /// <summary>Decides whether to show the cost columns.</summary>
    /// <param name="rows">The rows shown.</param>
    /// <param name="isOwner">Whether the signed-in user is the Owner.</param>
    /// <returns><see langword="true"/> only for the Owner when at least one shown row has a unit cost above zero.</returns>
    public static bool Show(IEnumerable<BalanceRowModel> rows, bool isOwner)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return isOwner && rows.Any(row => row.Balance.UnitCost > 0m);
    }
}
