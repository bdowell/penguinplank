using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using UnitTests.Marketing.Publishing.Fakes;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// A test-only command interceptor. It records every command text, can fail the first command that matches a predicate (a
/// stand-in for a database failure between the statements of a composite operation), and can run an action just before a matching
/// command (to model a concurrent writer that wins a race between two statements). It exists only in the test assembly.
/// </summary>
internal sealed class CommandProbe : DbCommandInterceptor
{
    private readonly ConcurrentQueue<string> _commands = new();
    private Func<string, bool>? _failWhen;
    private Func<string, bool>? _hookWhen;
    private Func<Task>? _hook;
    private int _ordinal;
    private int _failAtOrdinal;
    private int _fired;

    /// <summary>Gets the command texts seen so far, in execution order.</summary>
    public IReadOnlyList<string> Commands => [.. _commands];

    /// <summary>Gets a value indicating whether the failure armed with <see cref="FailNthCommand"/> has been injected.</summary>
    public bool InjectedFailureFired => Volatile.Read(ref _fired) == 1;

    /// <summary>Fails the command with this 1-based ordinal (counted from now, over every command of every kind), with <see cref="InjectedFailureException"/>.</summary>
    /// <param name="ordinal">The 1-based ordinal of the command to fail.</param>
    public void FailNthCommand(int ordinal)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ordinal, 1);
        Volatile.Write(ref _ordinal, 0);
        Volatile.Write(ref _fired, 0);
        Volatile.Write(ref _failAtOrdinal, ordinal);
    }

    /// <summary>A predicate for the row-locking read of a table (<c>UPDLOCK</c> or <c>XLOCK</c> hint).</summary>
    /// <param name="table">The table name.</param>
    /// <returns>The predicate.</returns>
    public static Func<string, bool> LockRead(string table) =>
        text => (text.Contains("UPDLOCK", StringComparison.Ordinal) || text.Contains("XLOCK", StringComparison.Ordinal)) && text.Contains($"[{table}]", StringComparison.Ordinal);

    /// <summary>Fails the first later command whose text matches, with <see cref="InjectedFailureException"/>.</summary>
    /// <param name="when">The command text predicate.</param>
    public void FailOnce(Func<string, bool> when) => _failWhen = when;

    /// <summary>Runs <paramref name="action"/> once, just before the first later command whose text matches.</summary>
    /// <param name="when">The command text predicate.</param>
    /// <param name="action">The action to run.</param>
    public void RunBefore(Func<string, bool> when, Func<Task> action)
    {
        _hookWhen = when;
        _hook = action;
    }

    /// <summary>Forgets the commands seen so far.</summary>
    public void Clear() => _commands.Clear();

    /// <summary>A predicate for an <c>UPDATE</c> of a table.</summary>
    /// <param name="table">The table name.</param>
    /// <returns>The predicate.</returns>
    public static Func<string, bool> UpdateOf(string table) =>
        text => text.Contains("UPDATE [", StringComparison.Ordinal) && text.Contains($"[{table}]", StringComparison.Ordinal);

    /// <summary>A predicate for an <c>INSERT</c> into a table.</summary>
    /// <param name="table">The table name.</param>
    /// <returns>The predicate.</returns>
    public static Func<string, bool> InsertInto(string table) =>
        text => text.Contains($"INSERT INTO [{table}]", StringComparison.Ordinal);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await ObserveAsync(command.CommandText).ConfigureAwait(false);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await ObserveAsync(command.CommandText).ConfigureAwait(false);
        return result;
    }

    public override async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        await ObserveAsync(command.CommandText).ConfigureAwait(false);
        return result;
    }

    private async Task ObserveAsync(string text)
    {
        _commands.Enqueue(text);
        Func<string, bool>? hookWhen = _hookWhen;
        Func<Task>? hook = _hook;
        if (hookWhen is not null && hook is not null && hookWhen(text) && ReferenceEquals(Interlocked.CompareExchange(ref _hook, null, hook), hook))
        {
            await hook().ConfigureAwait(false);
        }

        int failAt = Volatile.Read(ref _failAtOrdinal);
        if (failAt > 0 && Interlocked.Increment(ref _ordinal) == failAt)
        {
            Volatile.Write(ref _fired, 1);
            throw InjectedFailureException.ForStep($"command #{failAt}: " + (text.Length > 60 ? text[..60] : text));
        }

        Func<string, bool>? failWhen = _failWhen;
        if (failWhen is not null && failWhen(text) && ReferenceEquals(Interlocked.CompareExchange(ref _failWhen, null, failWhen), failWhen))
        {
            throw InjectedFailureException.ForStep(text.Length > 60 ? text[..60] : text);
        }
    }
}
