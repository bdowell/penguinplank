namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// A file-level import failure with its stable code, the limit that was violated, the value found,
/// and the position where applicable. Absent facts are <see langword="null"/>.
/// </summary>
/// <param name="Code">The stable error code.</param>
/// <param name="Message">A description safe to show to the Owner.</param>
/// <param name="Limit">The violated limit, when a numeric limit applies.</param>
/// <param name="Found">The value found, when a numeric limit applies.</param>
/// <param name="RecordNumber">The Record_Number, when the error is tied to a record.</param>
/// <param name="LineNumber">The Line_Number, when the error is tied to a line.</param>
/// <param name="Column">The column name or position, when the error is tied to a column.</param>
public sealed record ImportFileError(
    ImportFileErrorCode Code,
    string Message,
    long? Limit = null,
    long? Found = null,
    int? RecordNumber = null,
    int? LineNumber = null,
    string? Column = null);

/// <summary>The outcome of a file-level import step: a value, or a single <see cref="ImportFileError"/>.</summary>
/// <typeparam name="T">The value produced on success.</typeparam>
public sealed class ImportFileResult<T>
{
    private readonly T? _value;
    private readonly ImportFileError? _error;

    internal ImportFileResult(T? value, ImportFileError? error)
    {
        _value = value;
        _error = error;
    }

    /// <summary>Gets a value indicating whether the step succeeded.</summary>
    public bool IsSuccess => _error is null;

    /// <summary>Gets the value. Throws when the result is a failure.</summary>
    public T Value => _error is null
        // A success is created with its value, so the value is set whenever there is no error.
        ? _value!
        : throw new InvalidOperationException("A failed result has no value.");

    /// <summary>Gets the error. Throws when the result is a success.</summary>
    public ImportFileError Error => _error
        ?? throw new InvalidOperationException("A successful result has no error.");

}

/// <summary>Factory methods for <see cref="ImportFileResult{T}"/>.</summary>
public static class ImportFileResult
{
    /// <summary>Creates a successful result.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="value">The produced value.</param>
    public static ImportFileResult<T> Success<T>(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new ImportFileResult<T>(value, null);
    }

    /// <summary>Creates a failed result.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="error">The file-level error.</param>
    public static ImportFileResult<T> Failure<T>(ImportFileError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new ImportFileResult<T>(default, error);
    }
}
