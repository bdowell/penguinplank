using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Expenses;

/// <summary>A business expense and the owner's tax-review classification.</summary>
public sealed class BusinessExpense : VersionedEntity
{
    public DateOnly Date { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public decimal? DeductiblePercent { get; set; }
}
