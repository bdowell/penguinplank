namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>The exception a fake store throws when <see cref="WriteFaultInjector"/> fires, standing in for a database or I/O failure.</summary>
public sealed class InjectedFailureException : Exception
{
    /// <summary>Creates the exception.</summary>
    public InjectedFailureException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">The message.</param>
    public InjectedFailureException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and inner exception.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The inner exception.</param>
    public InjectedFailureException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception for a named step.</summary>
    /// <param name="stepName">The step that failed.</param>
    /// <returns>The exception.</returns>
    public static InjectedFailureException ForStep(string stepName) => new($"Injected failure at step '{stepName}'.");
}
