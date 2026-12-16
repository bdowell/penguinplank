using System.Buffers.Binary;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>
/// Shared plumbing of the publishing stores: one transaction per operation on a context created for that operation,
/// row-version conversion and SQL error classification.
/// </summary>
/// <remarks>
/// Each store operation creates its own context from the injected factory, so one store instance is safe to use from
/// many threads and every concurrent caller has its own connection and transaction. The isolation level is the SQL Server
/// default (READ COMMITTED); correctness comes from the row locks (<c>UPDLOCK, ROWLOCK</c> or <c>XLOCK</c>) taken by the
/// first read of the operation, the conditional <c>UPDATE</c> predicates and the unique indexes. No operation holds a
/// transaction open across an external call, except the prepared-image purge whose byte delete is a local file delete
/// that must run while the image row is locked.
/// </remarks>
internal static class PublishingStoreSupport
{
    public const int UniqueIndexViolation = 2601;
    public const int UniqueConstraintViolation = 2627;
    public const int ForeignKeyViolation = 547;

    /// <summary>
    /// Runs <paramref name="work"/> in one explicit transaction on a new context. The transaction commits only when the work
    /// asks for it; any other exit (a refusal, an exception, a cancellation) rolls it back.
    /// </summary>
    public static async Task<TResult> RunAsync<TResult>(
        IDbContextFactory<PenguinPlankDbContext> factory,
        Func<PenguinPlankDbContext, CancellationToken, Task<TransactionOutcome<TResult>>> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(work);
        await using PenguinPlankDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();
        return await strategy
            .ExecuteAsync(
                async token =>
                {
                    db.ChangeTracker.Clear();
                    await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
                    TransactionOutcome<TResult> outcome = await work(db, token).ConfigureAwait(false);
                    if (outcome.Commit)
                    {
                        await transaction.CommitAsync(token).ConfigureAwait(false);
                    }
                    else
                    {
                        await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    }

                    return outcome.Result;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Converts a SQL <c>rowversion</c> to the opaque store version (big-endian, the order SQL Server compares in).</summary>
    public static StoreVersion ToVersion(byte[] rowVersion)
    {
        ArgumentNullException.ThrowIfNull(rowVersion);
        return new StoreVersion(BinaryPrimitives.ReadUInt64BigEndian(rowVersion));
    }

    /// <summary>Converts a store version back to the 8 bytes of a SQL <c>rowversion</c>.</summary>
    public static byte[] ToRowVersion(StoreVersion version)
    {
        byte[] bytes = new byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, version.Value);
        return bytes;
    }

    /// <summary>Returns whether the exception is a unique index or constraint violation, optionally naming the index.</summary>
    public static bool IsUniqueViolation(Exception exception, string? indexOrConstraintName = null)
    {
        SqlException? sql = FindSqlException(exception);
        return sql is not null
            && sql.Errors.Cast<SqlError>().Any(error =>
                error.Number is UniqueIndexViolation or UniqueConstraintViolation
                && (indexOrConstraintName is null || error.Message.Contains(indexOrConstraintName, StringComparison.Ordinal)));
    }

    /// <summary>Returns whether the exception is a foreign key violation, optionally naming the constraint.</summary>
    public static bool IsForeignKeyViolation(Exception exception, string? constraintName = null)
    {
        SqlException? sql = FindSqlException(exception);
        return sql is not null
            && sql.Errors.Cast<SqlError>().Any(error =>
                error.Number == ForeignKeyViolation
                && (constraintName is null || error.Message.Contains(constraintName, StringComparison.Ordinal)));
    }

    private static SqlException? FindSqlException(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql)
            {
                return sql;
            }
        }

        return null;
    }
}

/// <summary>The result of one transactional unit and whether its transaction commits.</summary>
/// <typeparam name="TResult">The result type.</typeparam>
/// <param name="Result">The result to return to the caller.</param>
/// <param name="Commit">True to commit; false to roll back (a refusal or a lost race).</param>
internal readonly record struct TransactionOutcome<TResult>(TResult Result, bool Commit)
{
    /// <summary>The unit succeeded: commit.</summary>
    public static TransactionOutcome<TResult> Committed(TResult result) => new(result, true);

    /// <summary>The unit was refused or lost a race: roll back and return the typed result.</summary>
    public static TransactionOutcome<TResult> RolledBack(TResult result) => new(result, false);
}
