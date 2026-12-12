using System.Globalization;

namespace PenguinPlank.Web.Stock;

/// <summary>Words the summary line above the Balances table (requirement 2.6).</summary>
public static class BalanceSummaryText
{
    /// <summary>Words the units and items shown.</summary>
    /// <param name="rows">The rows shown.</param>
    /// <returns>
    /// "N units across M items", with "unit" when the total is exactly one and "item" when there is exactly one row.
    /// Numbers use thousands separators in the invariant culture.
    /// </returns>
    public static string For(IReadOnlyCollection<BalanceRowModel> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        long units = rows.Sum(row => (long)row.Balance.Quantity);
        int items = rows.Count;
        string unitWord = units == 1 ? "unit" : "units";
        string itemWord = items == 1 ? "item" : "items";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{units:N0} {unitWord} across {items:N0} {itemWord}");
    }
}
