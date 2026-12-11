using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Administration;
using PenguinPlank.Contracts.Expenses;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Requirement 4 and 6.2 for the Expenses_Page: the "Needs review" badge and row tint, the unreviewed count badge,
/// and right-aligned tabular numbers in both tables.
/// </summary>
public sealed class ExpenseEditorEmphasisComponentTests : IDisposable
{
    private static readonly Guid s_reviewedId = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly Guid s_unreviewedId = Guid.Parse("eeeeeeee-0000-0000-0000-000000000002");

    private readonly BunitContext _context = new();
    private readonly FakeExpenses _expenses = new();

    public ExpenseEditorEmphasisComponentTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddSingleton<IExpenseApiClient>(_expenses);
        _context.Services.AddSingleton<IBusinessSettingsApiClient>(new FakeSettings());
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new FixedKeys());
        _context.Services.AddSingleton<ITextFileSaver>(new NoopFileSaver());
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public void ExpenseRow_NullDeductiblePercent_ShowsWarningBadgeAndTintsRow()
    {
        _expenses.Items = [Expense(s_unreviewedId, "Booth", null)];

        IRenderedComponent<ExpenseEditor> page = _context.Render<ExpenseEditor>();

        IElement row = ExpenseRows(page).Single();
        Assert.Contains("table-warning", row.ClassList);
        IElement? badge = row.Children[5].QuerySelector("span.badge");
        Assert.NotNull(badge);
        Assert.Equal("Needs review", badge.TextContent);
        Assert.Contains("text-bg-warning", badge.ClassList);
        Assert.Equal(["Edit", "Receipts"], row.QuerySelectorAll("button").Select(button => button.TextContent.Trim()));
    }

    [Fact]
    public void ExpenseRow_Reviewed_HasNoBadgeAndNoTint()
    {
        _expenses.Items = [Expense(s_reviewedId, "Lumber", 50m)];

        IRenderedComponent<ExpenseEditor> page = _context.Render<ExpenseEditor>();

        IElement row = ExpenseRows(page).Single();
        Assert.DoesNotContain("table-warning", row.ClassList);
        Assert.Null(row.QuerySelector("span.badge"));
        Assert.Equal("50%", row.Children[5].TextContent.Trim());
    }

    [Fact]
    public void SummaryRow_UnreviewedAboveZero_ShowsCountBadgeAndZeroStaysPlain()
    {
        _expenses.Items =
        [
            Expense(s_reviewedId, "Lumber", 100m),
            Expense(s_unreviewedId, "Booth", null),
        ];

        IRenderedComponent<ExpenseEditor> page = _context.Render<ExpenseEditor>();

        IElement[] rows = [.. SummaryTable(page).QuerySelectorAll("tbody tr")];
        IElement booth = rows.Single(row => row.Children[1].TextContent == "Booth");
        IElement lumber = rows.Single(row => row.Children[1].TextContent == "Lumber");
        IElement? badge = booth.Children[4].QuerySelector("span.badge");
        Assert.NotNull(badge);
        Assert.Equal("1", badge.TextContent);
        Assert.Equal("1 unreviewed", badge.GetAttribute("aria-label"));
        Assert.Contains("text-bg-warning", badge.ClassList);
        Assert.Null(lumber.Children[4].QuerySelector("span.badge"));
        Assert.Equal("0", lumber.Children[4].TextContent.Trim());
    }

    [Fact]
    public void Tables_MoneyAndCountColumns_AreRightAlignedWithTabularNumbers()
    {
        _expenses.Items = [Expense(s_unreviewedId, "Booth", null)];

        IRenderedComponent<ExpenseEditor> page = _context.Render<ExpenseEditor>();

        AssertNumberColumns(SummaryTable(page), [2, 3, 4], ["Spending", "Reviewed deduction estimate", "Unreviewed"]);
        AssertNumberColumns(ExpenseTable(page), [4, 5], ["Amount", "Deductible %"]);
        Assert.DoesNotContain("text-end", SummaryTable(page).QuerySelectorAll("thead th")[0].ClassList);
        Assert.DoesNotContain("text-end", ExpenseTable(page).QuerySelectorAll("thead th")[1].ClassList);
    }

    private static void AssertNumberColumns(IElement table, int[] columns, string[] headers)
    {
        IHtmlCollection<IElement> headerCells = table.QuerySelectorAll("thead th");
        IElement bodyRow = table.QuerySelector("tbody tr")!;
        for (int index = 0; index < columns.Length; index++)
        {
            IElement header = headerCells[columns[index]];
            Assert.Equal(headers[index], header.TextContent);
            Assert.Contains("text-end", header.ClassList);
            Assert.Contains("tabular-nums", header.ClassList);
            IElement cell = bodyRow.Children[columns[index]];
            Assert.Contains("text-end", cell.ClassList);
            Assert.Contains("tabular-nums", cell.ClassList);
        }
    }

    private static IElement SummaryTable(IRenderedComponent<ExpenseEditor> page) => page.FindAll("table")[0];

    private static IElement ExpenseTable(IRenderedComponent<ExpenseEditor> page) => page.FindAll("table")[1];

    private static IElement[] ExpenseRows(IRenderedComponent<ExpenseEditor> page) =>
        [.. ExpenseTable(page).QuerySelectorAll("tbody tr")];

    private static ExpenseResponse Expense(Guid id, string category, decimal? deductiblePercent) =>
        new(id, new DateOnly(2030, 3, 1), category, "Vendor", "", 40m, "USD", deductiblePercent, "\"1\"");

    private sealed class FakeExpenses : IExpenseApiClient
    {
        public IReadOnlyList<ExpenseResponse> Items { get; set; } = [];

        public Task<ApiResult<IReadOnlyList<ExpenseResponse>>> ListAsync(int year) => Task.FromResult(ApiResult.Success(Items));

        public Task<ApiResult> CreateAsync(ExpenseContract draft, string key) => Task.FromResult(ApiResult.Success());

        public Task<ApiResult> UpdateAsync(Guid id, ExpenseContract draft, string eTag) => Task.FromResult(ApiResult.Success());

        public Task<ApiResult<IReadOnlyList<ReceiptResponse>>> ListReceiptsAsync(Guid expenseId) =>
            Task.FromResult(ApiResult.Success<IReadOnlyList<ReceiptResponse>>([]));

        public Task<ApiResult<ReceiptResponse>> UploadReceiptAsync(Guid expenseId, Guid receiptId, byte[] content, string contentType) =>
            throw new NotSupportedException("Receipts are not exercised by these tests.");
    }

    private sealed class FakeSettings : IBusinessSettingsApiClient
    {
        public Task<ApiResult<BusinessSettingsResponse>> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new BusinessSettingsResponse
            {
                Timezone = "America/Los_Angeles",
                Currency = "USD",
                DefaultLaborRate = 0m,
                DefaultOverheadRate = 0m,
                DefaultDimensionUnit = "in",
                ImageSizeLimitBytes = 1,
                VideoSizeLimitBytes = 1,
                ETag = "\"1\"",
            }));

        public Task<ApiResult<BusinessSettingsResponse>> UpdateAsync(
            UpdateBusinessSettingsContract settings, string eTag, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Settings are not edited on the Expenses_Page.");
    }

    private sealed class FixedKeys : IIdempotencyKeyGenerator
    {
        public string NewKey() => "key-1";
    }

    private sealed class NoopFileSaver : ITextFileSaver
    {
        public ValueTask SaveAsync(string fileName, string text, string contentType, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }
}
