using System.Globalization;
using System.Text;
using PenguinPlank.Contracts.Expenses;

namespace PenguinPlank.Web.Expenses;

/// <summary>Yearly totals, separated by currency and manually entered category.</summary>
public sealed record ExpenseSummary(string Currency, string Category, decimal Spending, decimal ReviewedEstimate, int UnreviewedCount);

public static class ExpenseReport
{
    public static IReadOnlyList<ExpenseSummary> Summarize(IEnumerable<ExpenseResponse> expenses) =>
        [.. expenses.GroupBy(expense => (expense.Currency, expense.Category))
            .OrderBy(group => group.Key.Currency, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Category, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ExpenseSummary(group.Key.Currency, group.Key.Category,
                group.Sum(expense => expense.Amount),
                group.Sum(expense => expense.DeductiblePercent is decimal percent
                    ? decimal.Round(expense.Amount * percent / 100m, 2, MidpointRounding.AwayFromZero) : 0m),
                group.Count(expense => expense.DeductiblePercent is null)))];

    public static string ToCsv(IEnumerable<ExpenseSummary> summaries)
    {
        var result = new StringBuilder("Currency,Category,Spending,Reviewed deduction estimate,Unreviewed expenses\r\n");
        foreach (ExpenseSummary summary in summaries)
        {
            result.Append(CsvText(summary.Currency)).Append(',').Append(CsvText(summary.Category)).Append(',')
                .Append(summary.Spending.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(summary.ReviewedEstimate.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(summary.UnreviewedCount.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        }

        return result.ToString();
    }

    private static string CsvText(string value)
    {
        string trimmed = value.TrimStart();
        if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0], StringComparison.Ordinal))
        {
            value = "'" + value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
