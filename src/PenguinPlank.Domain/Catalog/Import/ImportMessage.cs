namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>A Row_Message: one diagnostic about one file record.</summary>
/// <param name="Code">One of the stable <see cref="ImportMessageCodes"/> values.</param>
/// <param name="Severity">The severity the catalog assigns to <paramref name="Code"/>.</param>
/// <param name="RecordNumber">The 1-based position of the record among data records.</param>
/// <param name="LineNumber">The 1-based physical line on which the record starts.</param>
/// <param name="Column">The column the message is about, or <see langword="null"/> when it concerns the whole record.</param>
/// <param name="Description">
/// A description safe to show to the Owner. It names columns and limits; the only source values it may contain are
/// the Handle, the SKU, and the offending value of a <see cref="ImportMessageCodes.PriceInvalid"/> message.
/// </param>
public sealed record ImportMessage(
    string Code,
    ImportSeverity Severity,
    int RecordNumber,
    int LineNumber,
    string? Column,
    string Description)
{
    /// <summary>Creates a message whose severity is taken from the message code catalog.</summary>
    /// <param name="code">A code defined in <see cref="ImportMessageCodes"/>.</param>
    /// <param name="recordNumber">The 1-based Record_Number.</param>
    /// <param name="lineNumber">The 1-based Line_Number.</param>
    /// <param name="column">The column, or <see langword="null"/>.</param>
    /// <param name="description">The description.</param>
    /// <returns>The message.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="code"/> is not in the catalog.</exception>
    public static ImportMessage Create(string code, int recordNumber, int lineNumber, string? column, string description)
    {
        ArgumentNullException.ThrowIfNull(description);
        return new ImportMessage(code, ImportMessageCodes.SeverityOf(code), recordNumber, lineNumber, column, description);
    }
}
