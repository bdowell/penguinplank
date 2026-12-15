namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>
/// Programmable failure injection for the in-memory stores. A composite store operation calls <see cref="Step"/> before
/// each individual write. The injector can throw on a named step or on the Nth step since it was armed, so a test can
/// prove that a failure between two writes of one operation leaves no partial state.
/// </summary>
public sealed class WriteFaultInjector
{
    private readonly object _sync = new();
    private readonly List<string> _steps = [];
    private int? _failOnNth;
    private string? _failOnName;

    /// <summary>Gets the steps seen since the injector was last reset.</summary>
    public IReadOnlyList<string> Steps
    {
        get
        {
            lock (_sync)
            {
                return [.. _steps];
            }
        }
    }

    /// <summary>Fails the Nth step from now (1 is the next step). Clears any earlier arming.</summary>
    /// <param name="n">The one-based step number.</param>
    public void FailOnNthStep(int n)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(n, 1);
        lock (_sync)
        {
            _steps.Clear();
            _failOnName = null;
            _failOnNth = n;
        }
    }

    /// <summary>Fails the next step with this name. Clears any earlier arming.</summary>
    /// <param name="stepName">The step name.</param>
    public void FailOnStep(string stepName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepName);
        lock (_sync)
        {
            _steps.Clear();
            _failOnNth = null;
            _failOnName = stepName;
        }
    }

    /// <summary>Disarms the injector and clears the step log.</summary>
    public void Reset()
    {
        lock (_sync)
        {
            _steps.Clear();
            _failOnNth = null;
            _failOnName = null;
        }
    }

    /// <summary>Records a step and throws when it is the armed one. Called by the fakes before each write.</summary>
    /// <param name="stepName">The step name.</param>
    /// <exception cref="InjectedFailureException">The step is the armed one.</exception>
    public void Step(string stepName)
    {
        lock (_sync)
        {
            _steps.Add(stepName);
            bool nth = _failOnNth is { } n && _steps.Count == n;
            bool named = _failOnName is not null && string.Equals(_failOnName, stepName, StringComparison.Ordinal);
            if (nth || named)
            {
                _failOnNth = null;
                _failOnName = null;
                throw InjectedFailureException.ForStep(stepName);
            }
        }
    }
}
