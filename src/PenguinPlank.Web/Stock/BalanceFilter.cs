namespace PenguinPlank.Web.Stock;

/// <summary>The Balances filters of the Inventory page (requirements 2.4, 2.5 and 3.4).</summary>
/// <param name="Text">The filter box text, or <see langword="null"/> when empty.</param>
/// <param name="HideZero">Whether rows with a quantity of zero are hidden. On by default.</param>
/// <param name="OnlyDifferences">Whether only rows with a difference badge are shown. Off by default.</param>
public sealed record BalanceFilter(string? Text, bool HideZero = true, bool OnlyDifferences = false)
{
    /// <summary>Applies the filters.</summary>
    /// <param name="rows">The rows to filter.</param>
    /// <returns>
    /// The rows, in input order, whose product name, variant name or SKU contains the trimmed text ignoring case (every row
    /// when the text is blank), without zero-quantity rows when <see cref="HideZero"/> is on, and only rows with a
    /// difference when <see cref="OnlyDifferences"/> is on.
    /// </returns>
    public IReadOnlyList<BalanceRowModel> Apply(IEnumerable<BalanceRowModel> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        string text = Text?.Trim() ?? string.Empty;
        return rows
            .Where(row => !HideZero || row.Balance.Quantity != 0)
            .Where(row => !OnlyDifferences || row.Difference is not null)
            .Where(row => text.Length == 0 || Matches(row, text))
            .ToList();
    }

    private static bool Matches(BalanceRowModel row, string text) =>
        row.ProductName.Contains(text, StringComparison.OrdinalIgnoreCase)
        || row.VariantName.Contains(text, StringComparison.OrdinalIgnoreCase)
        || row.Sku.Contains(text, StringComparison.OrdinalIgnoreCase);
}
