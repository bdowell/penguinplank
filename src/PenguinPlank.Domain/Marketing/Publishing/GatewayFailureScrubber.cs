namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Pure function turning an exception raised by a platform gateway call into a safe failure
/// message (requirements 4.7 and 7.7). The exception message, inner messages, stack trace, data
/// dictionary, request URL, headers and response body are never read, because any of them can
/// carry credentials. Only the exception category and, for HTTP failures, the numeric status code
/// are used, plus one type check: a <see cref="TaskCanceledException"/> counts as a timeout only when
/// its inner exception is a <see cref="TimeoutException"/> (the shape <c>HttpClient</c> uses for its own
/// timeout); any other cancellation, such as a caller or shutdown token, is reported as canceled.
/// <para>
/// Callers must treat a timeout (or a cancellation) raised during a publish call as
/// <c>PublishingOutcomeUnknown</c>: the platform may have completed the post before the client gave up.
/// </para>
/// </summary>
public static class GatewayFailureScrubber
{
    /// <summary>The message for a timeout.</summary>
    public const string TimedOutMessage = "The platform request timed out.";

    /// <summary>The message for a cancelled request.</summary>
    public const string CanceledMessage = "The platform request was canceled.";

    /// <summary>The message for a network failure without an HTTP status.</summary>
    public const string NetworkFailureMessage = "The platform request could not be completed.";

    /// <summary>Converts an exception to a failure message that contains no URL, header or body.</summary>
    /// <param name="exception">The exception raised by the gateway call.</param>
    /// <returns>A short, fixed-vocabulary message.</returns>
    public static string ToFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        Exception cause = Unwrap(exception);

        return cause switch
        {
            TimeoutException => TimedOutMessage,
            TaskCanceledException { InnerException: TimeoutException } => TimedOutMessage,
            OperationCanceledException => CanceledMessage,
            HttpRequestException { StatusCode: { } statusCode } =>
                $"The platform returned HTTP status {(int)statusCode}.",
            HttpRequestException => NetworkFailureMessage,
            _ => $"The platform request failed ({cause.GetType().Name}).",
        };
    }

    private static Exception Unwrap(Exception exception)
    {
        Exception current = exception;
        while (current is AggregateException { InnerExceptions.Count: 1 } aggregate)
        {
            current = aggregate.InnerExceptions[0];
        }

        return current;
    }
}
