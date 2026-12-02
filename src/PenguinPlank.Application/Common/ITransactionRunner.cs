using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Common;

/// <summary>
/// Runs a unit of work in one explicit database transaction, so a use case owns the transaction without
/// depending on the database (decision D5). Shared by every module that needs an atomic multi-write operation.
/// </summary>
public interface ITransactionRunner
{
    /// <summary>
    /// Runs <paramref name="work"/> in a transaction. Commits when it returns success. Rolls back and returns the
    /// failure when it returns a failed result. Rolls back, discards pending changes, and rethrows when it throws.
    /// </summary>
    /// <typeparam name="T">The value produced on success.</typeparam>
    /// <param name="work">The work to run; it receives <paramref name="cancellationToken"/>.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The result of <paramref name="work"/>.</returns>
    /// <exception cref="InvalidOperationException">A transaction is already running.</exception>
    Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken);
}
