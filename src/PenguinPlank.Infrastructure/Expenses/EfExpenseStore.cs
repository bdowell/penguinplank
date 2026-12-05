using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Expenses;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Expenses;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Expenses;

/// <summary>SQL Server persistence for business expenses.</summary>
public sealed class EfExpenseStore(
    PenguinPlankDbContext context, IIdentifierGenerator ids, TimeProvider clock, IConcurrentUpdateExecutor concurrency) : IExpenseStore
{
    public async Task<IReadOnlyList<ExpenseRecord>> ListAsync(int year, CancellationToken cancellationToken)
    {
        DateOnly start = new(year, 1, 1);
        IQueryable<BusinessExpense> query = context.Set<BusinessExpense>().AsNoTracking().Where(row => row.Date >= start);
        if (year < 9999)
        {
            DateOnly end = new(year + 1, 1, 1);
            query = query.Where(row => row.Date < end);
        }

        List<BusinessExpense> rows = await query.OrderByDescending(row => row.Date).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(row => new ExpenseRecord(row.Id, row.Date, row.Category, row.Vendor, row.Description,
            row.Amount, row.Currency, row.DeductiblePercent, ETag.Encode(row.RowVersion)))];
    }

    public async Task<Result> CreateAsync(ExpenseDraft draft, CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.GetUtcNow();
        var expense = new BusinessExpense { Id = ids.NewId(), CreatedAtUtc = now, UpdatedAtUtc = now };
        Apply(expense, draft);
        context.Set<BusinessExpense>().Add(expense);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<Result> UpdateAsync(Guid id, ExpenseDraft draft, byte[] version, CancellationToken cancellationToken)
    {
        BusinessExpense? expense = await context.Set<BusinessExpense>().SingleOrDefaultAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false);
        if (expense is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The expense does not exist.");
        }

        Apply(expense, draft);
        expense.UpdatedAtUtc = clock.GetUtcNow();
        context.Entry(expense).Property(row => row.UpdatedAtUtc).IsModified = true;
        return await concurrency.ExecuteAsync(expense, version, cancellationToken).ConfigureAwait(false);
    }

    private static void Apply(BusinessExpense expense, ExpenseDraft draft)
    {
        expense.Date = draft.Date;
        expense.Category = draft.Category;
        expense.Vendor = draft.Vendor;
        expense.Description = draft.Description;
        expense.Amount = draft.Amount;
        expense.Currency = draft.Currency;
        expense.DeductiblePercent = draft.DeductiblePercent;
    }
}
