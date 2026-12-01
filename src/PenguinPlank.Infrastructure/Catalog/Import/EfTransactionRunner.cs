using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// The EF Core implementation of <see cref="ITransactionRunner"/>. The whole unit of work, including the
/// transaction, runs inside the context's execution strategy, because a retrying strategy rejects a
/// user-initiated transaction that is not wrapped by it. A retry therefore re-runs the work against a cleared
/// change tracker.
/// </summary>
public sealed class EfTransactionRunner : ITransactionRunner
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the runner over the scoped application database context.</summary>
    /// <param name="dbContext">The scoped EF Core context shared with the stores used by the work.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfTransactionRunner(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<Result<T>> RunAsync<T>(
        Func<CancellationToken, Task<Result<T>>> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (_dbContext.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("A transaction is already running; nested transactions are not supported.");
        }

        IExecutionStrategy strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy
            .ExecuteAsync(
                async token =>
                {
                    await using IDbContextTransaction transaction = await _dbContext.Database
                        .BeginTransactionAsync(token)
                        .ConfigureAwait(false);

                    Result<T> result;
                    try
                    {
                        result = await work(token).ConfigureAwait(false);
                    }
                    catch
                    {
                        await RollBackAsync(transaction).ConfigureAwait(false);
                        throw;
                    }

                    if (result.IsFailure)
                    {
                        await RollBackAsync(transaction).ConfigureAwait(false);
                        return result;
                    }

                    await transaction.CommitAsync(token).ConfigureAwait(false);
                    return result;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    // The rollback ignores the caller's token so a cancelled request still rolls back, then drops the pending
    // changes so a later SaveChanges (the failure audit) cannot write them.
    private async Task RollBackAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _dbContext.ChangeTracker.Clear();
        }
    }
}
