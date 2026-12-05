namespace PenguinPlank.Contracts.Expenses;

/// <summary>Expense values entered by the owner.</summary>
public sealed record ExpenseContract(DateOnly Date, string Category, string Vendor, string Description,
    decimal Amount, string Currency, decimal? DeductiblePercent);

/// <summary>Saved expense including its concurrency token.</summary>
public sealed record ExpenseResponse(Guid Id, DateOnly Date, string Category, string Vendor, string Description,
    decimal Amount, string Currency, decimal? DeductiblePercent, string ETag);
