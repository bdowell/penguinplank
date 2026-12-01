namespace PenguinPlank.Domain.Common;

/// <summary>
/// An expected business failure: a stable <see cref="ErrorCode"/> paired with a
/// human-readable message safe to surface to a caller.
/// </summary>
/// <remarks>
/// A <see cref="BusinessError"/> deliberately carries no exception, stack trace,
/// or secret. The message describes the business condition only and must never
/// embed credentials, SQL text, or other sensitive detail (coding-standards §6).
/// </remarks>
public readonly record struct BusinessError
{
    /// <summary>
    /// Creates an error with the given stable code and caller-safe message.
    /// </summary>
    /// <param name="code">The stable business error code. Must not be <see cref="ErrorCode.None"/>.</param>
    /// <param name="message">A non-empty, caller-safe description of the failure.</param>
    /// <exception cref="System.ArgumentException">
    /// Thrown when <paramref name="code"/> is <see cref="ErrorCode.None"/> or
    /// <paramref name="message"/> is null, empty, or whitespace. A malformed
    /// error is a programming mistake, not an expected business failure, so it
    /// surfaces as an exception.
    /// </exception>
    public BusinessError(ErrorCode code, string message)
    {
        if (code == ErrorCode.None)
        {
            throw new System.ArgumentException(
                "A failure error cannot use ErrorCode.None.",
                nameof(code));
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            throw new System.ArgumentException(
                "An error message must be a non-empty, caller-safe description.",
                nameof(message));
        }

        Code = code;
        Message = message;
        _rows = null;
        _rowCount = 0;
    }

    /// <summary>
    /// Creates an error that also names the input rows it concerns.
    /// </summary>
    /// <param name="code">The stable business error code. Must not be <see cref="ErrorCode.None"/>.</param>
    /// <param name="message">A non-empty, caller-safe description of the failure.</param>
    /// <param name="rows">The rows the failure concerns; the caller may list fewer than <paramref name="rowCount"/>.</param>
    /// <param name="rowCount">The total number of rows the failure concerns.</param>
    /// <exception cref="System.ArgumentException">Thrown for the same reasons as the two-argument constructor.</exception>
    /// <exception cref="System.ArgumentNullException"><paramref name="rows"/> is <see langword="null"/>.</exception>
    public BusinessError(ErrorCode code, string message, System.Collections.Generic.IReadOnlyList<BusinessErrorRow> rows, int rowCount)
        : this(code, message)
    {
        System.ArgumentNullException.ThrowIfNull(rows);
        _rows = rows;
        _rowCount = rowCount;
    }

    private readonly System.Collections.Generic.IReadOnlyList<BusinessErrorRow>? _rows;

    private readonly int _rowCount;

    /// <summary>Gets the rows the failure names.</summary>
    /// <remarks>
    /// This is a method, not a property, so the public property surface stays exactly <c>Code</c> and
    /// <c>Message</c> (see the BusinessError surface test). The rows are plain caller-safe data.
    /// </remarks>
    /// <returns>The named rows, or an empty list when the failure names none.</returns>
    public System.Collections.Generic.IReadOnlyList<BusinessErrorRow> GetRows() => _rows ?? [];

    /// <summary>Gets the total number of rows the failure concerns, which may exceed the rows listed.</summary>
    /// <returns>The total row count, or zero when the failure names no rows.</returns>
    public int GetRowCount() => _rowCount;

    /// <summary>The stable business error code identifying the failure.</summary>
    public ErrorCode Code { get; }

    /// <summary>A caller-safe, human-readable description of the failure.</summary>
    public string Message { get; }
}
