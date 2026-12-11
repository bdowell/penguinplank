using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace IntegrationTests.Support;

/// <summary>
/// A logger provider that never stores a log line. It checks every entry written by the hosted application (message,
/// structured values, scope-free exception text) against the needles a test is watching and records only the matches,
/// so a test can prove that a secret value never reached any log output without keeping the whole log in memory.
/// </summary>
internal sealed class LogLeakProbe : ILoggerProvider
{
    private readonly ConcurrentQueue<LogLeak> _leaks = new();
    private ImmutableArray<string> _needles = [];

    /// <summary>Starts watching for a needle; entries written from now on are checked against it.</summary>
    /// <param name="needle">The text that must not appear in a log entry.</param>
    public void Watch(string needle)
    {
        ArgumentException.ThrowIfNullOrEmpty(needle);
        ImmutableInterlocked.Update(ref _needles, current => current.Contains(needle) ? current : current.Add(needle));
    }

    /// <summary>Returns the entries that contained the needle since it was watched.</summary>
    /// <param name="needle">A watched needle.</param>
    /// <returns>The matching entries.</returns>
    public IReadOnlyList<LogLeak> LeaksOf(string needle)
    {
        return [.. _leaks.Where(leak => leak.Needle == needle)];
    }

    public ILogger CreateLogger(string categoryName) => new ProbeLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void Check(string category, LogLevel level, string text)
    {
        foreach (string needle in _needles)
        {
            if (text.Contains(needle, StringComparison.Ordinal))
            {
                _leaks.Enqueue(new LogLeak(needle, category, level, text));
            }
        }
    }

    /// <summary>One log entry that contained a watched needle.</summary>
    /// <param name="Needle">The watched text.</param>
    /// <param name="Category">The logger category.</param>
    /// <param name="Level">The log level.</param>
    /// <param name="Text">The formatted entry.</param>
    internal sealed record LogLeak(string Needle, string Category, LogLevel Level, string Text);

    private sealed class ProbeLogger : ILogger
    {
        private readonly LogLeakProbe _probe;
        private readonly string _category;

        public ProbeLogger(LogLeakProbe probe, string category)
        {
            _probe = probe;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && !_probe._needles.IsEmpty;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            string text = formatter(state, exception);
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                text += " " + string.Join(' ', values.Select(pair => string.Create(CultureInfo.InvariantCulture, $"{pair.Key}={pair.Value}")));
            }

            if (exception is not null)
            {
                text += " " + exception;
            }

            _probe.Check(_category, logLevel, text);
        }
    }
}
