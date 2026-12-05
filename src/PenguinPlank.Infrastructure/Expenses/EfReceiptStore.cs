using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Expenses;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Expenses;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Expenses;

/// <summary>Stores receipts in the database so they are included in database backups.</summary>
public sealed class EfReceiptStore(PenguinPlankDbContext context, TimeProvider clock) : IReceiptStore
{
    public async Task<Result<IReadOnlyList<ReceiptRecord>>> ListAsync(Guid expenseId, CancellationToken cancellationToken)
    {
        if (!await context.Set<BusinessExpense>().AnyAsync(row => row.Id == expenseId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Failure<IReadOnlyList<ReceiptRecord>>(ErrorCode.NotFound, "The expense does not exist.");
        }

        List<ReceiptRecord> receipts = await context.Set<ExpenseReceipt>().AsNoTracking()
            .Where(row => row.ExpenseId == expenseId).OrderBy(row => row.CreatedAtUtc)
            .Select(row => new ReceiptRecord(row.Id, row.ContentType)).ToListAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success<IReadOnlyList<ReceiptRecord>>(receipts);
    }

    public async Task<Result<ReceiptContent>> GetAsync(Guid expenseId, Guid receiptId, CancellationToken cancellationToken)
    {
        ReceiptContent? receipt = await context.Set<ExpenseReceipt>().AsNoTracking()
            .Where(row => row.ExpenseId == expenseId && row.Id == receiptId)
            .Select(row => new ReceiptContent(row.ContentType, row.Content)).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return receipt is null
            ? Result.Failure<ReceiptContent>(ErrorCode.NotFound, "The receipt does not exist.")
            : Result.Success(receipt);
    }

    public async Task<Result> SaveAsync(Guid expenseId, Guid receiptId, ReceiptContent receipt, CancellationToken cancellationToken)
    {
        ExpenseReceipt? existing = await context.Set<ExpenseReceipt>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == receiptId, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return Compare(existing, expenseId, receipt);
        }

        if (!await context.Set<BusinessExpense>().AnyAsync(row => row.Id == expenseId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Failure(ErrorCode.NotFound, "The expense does not exist.");
        }

        DateTimeOffset now = clock.GetUtcNow();
        context.Set<ExpenseReceipt>().Add(new ExpenseReceipt
        {
            Id = receiptId,
            ExpenseId = expenseId,
            ContentType = receipt.ContentType,
            Content = receipt.Content,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            context.ChangeTracker.Clear();
            existing = await context.Set<ExpenseReceipt>().AsNoTracking()
                .SingleAsync(row => row.Id == receiptId, cancellationToken).ConfigureAwait(false);
            return Compare(existing, expenseId, receipt);
        }
    }

    private static Result Compare(ExpenseReceipt existing, Guid expenseId, ReceiptContent receipt) =>
        existing.ExpenseId == expenseId && existing.ContentType == receipt.ContentType && existing.Content.AsSpan().SequenceEqual(receipt.Content)
            ? Result.Success()
            : Result.Failure(ErrorCode.IdempotencyConflict, "This receipt identifier was already used for a different upload.");
}
