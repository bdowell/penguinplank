namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>Stable codes for record-level CSV syntax errors.</summary>
public static class CsvRecordErrorCodes
{
    /// <summary>A double quote appears inside an unquoted field.</summary>
    public const string StrayQuote = "CSV_STRAY_QUOTE";

    /// <summary>A character other than a delimiter follows the closing quote of a quoted field.</summary>
    public const string TextAfterClosingQuote = "CSV_TEXT_AFTER_CLOSING_QUOTE";

    /// <summary>The record has a different number of fields than the header.</summary>
    public const string FieldCountMismatch = "CSV_FIELD_COUNT_MISMATCH";
}
