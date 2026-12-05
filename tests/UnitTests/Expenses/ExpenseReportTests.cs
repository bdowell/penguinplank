using PenguinPlank.Contracts.Expenses;
using PenguinPlank.Web.Expenses;

namespace UnitTests.Expenses;

public sealed class ExpenseReportTests
{
    [Fact]
    public void SummarySeparatesCurrenciesAndKeepsUnreviewedOutOfEstimate()
    {
        ExpenseResponse[] expenses =
        [
            NewExpense("USD", "Wood", 10.01m, 50m),
            NewExpense("USD", "Wood", 3m, null),
            NewExpense("CAD", "Wood", 20m, 0m),
        ];
        IReadOnlyList<ExpenseSummary> summaries = ExpenseReport.Summarize(expenses);
        Assert.Equal(2, summaries.Count);
        ExpenseSummary usd = Assert.Single(summaries, item => item.Currency == "USD");
        Assert.Equal(13.01m, usd.Spending);
        Assert.Equal(5.01m, usd.ReviewedEstimate);
        Assert.Equal(1, usd.UnreviewedCount);
        Assert.Equal(0m, Assert.Single(summaries, item => item.Currency == "CAD").ReviewedEstimate);
    }

    [Fact]
    public void CsvEscapesFormulaAndQuotedCategory()
    {
        string csv = ExpenseReport.ToCsv([new ExpenseSummary("USD", "=SUM(\"x\")", 1.50m, 0m, 1)]);
        Assert.Contains("\"'=SUM(\"\"x\"\")\"", csv);
        Assert.Contains(",1.50,0.00,1\r\n", csv);
    }

    private static ExpenseResponse NewExpense(string currency, string category, decimal amount, decimal? percent) =>
        new(Guid.NewGuid(), new DateOnly(2026, 1, 1), category, "Shop", "", amount, currency, percent, "etag");
}
