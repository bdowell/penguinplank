using System.Globalization;
using System.Text;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Parses CSV text with a comma delimiter and CRLF or LF record delimiters. File-level violations
/// stop the scan and return no records. Record-level syntax errors skip the record and continue.
/// Cells of columns that are not retained are discarded as each record is read.
/// </summary>
public static class CsvParser
{
    /// <summary>Parses <paramref name="text"/>.</summary>
    /// <param name="text">The decoded file content, without a byte order mark.</param>
    /// <param name="limits">The file bounds to enforce.</param>
    /// <param name="retain">
    /// Decides, once per header column and from the header text as read, whether the column's cells are kept.
    /// <see langword="null"/> keeps every column.
    /// </param>
    /// <returns>The parsed records, or the first file-level error.</returns>
    public static ImportFileResult<CsvParseResult> Parse(string text, CsvLimits limits, Func<string, bool>? retain)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(limits);

        if (text.Length == 0)
        {
            return Fail(ImportFileErrorCode.Empty, "The file is empty. No data records were found.");
        }

        var scanner = new Scanner(text, limits.MaxFieldLength);
        RecordRead headerRead = scanner.ReadRecord(keep: null, storeLimit: limits.MaxColumns);
        ImportFileError? headerError = CheckHeaderRead(headerRead, limits);
        if (headerError is not null)
        {
            return ImportFileResult.Failure<CsvParseResult>(headerError);
        }

        string[] names = headerRead.Values.Select(value => value ?? string.Empty).ToArray();
        ImportFileError? columnError = CheckColumns(names);
        if (columnError is not null)
        {
            return ImportFileResult.Failure<CsvParseResult>(columnError);
        }

        bool[] keep = names.Select(name => retain is null || retain(name)).ToArray();
        var header = new CsvHeader(names, keep);

        var records = new List<CsvRecord>();
        var recordErrors = new List<CsvRecordError>();
        var emptyRecords = new List<CsvEmptyRecord>();
        int recordNumber = 0;
        while (!scanner.IsAtEnd)
        {
            recordNumber++;
            if (recordNumber > limits.MaxRecords)
            {
                return Fail(
                    ImportFileErrorCode.TooManyRecords,
                    $"The file has more than {limits.MaxRecords.ToString("N0", CultureInfo.InvariantCulture)} data records.",
                    limit: limits.MaxRecords,
                    found: recordNumber);
            }

            RecordRead read = scanner.ReadRecord(keep, storeLimit: int.MaxValue);
            ImportFileError? fileError = CheckDataRead(read, recordNumber, names, limits);
            if (fileError is not null)
            {
                return ImportFileResult.Failure<CsvParseResult>(fileError);
            }

            Classify(read, recordNumber, names.Length, records, recordErrors, emptyRecords);
        }

        if (records.Count == 0 && recordErrors.Count == 0)
        {
            return Fail(ImportFileErrorCode.NoDataRecords, "No data records were found after the header.");
        }

        return ImportFileResult.Success(new CsvParseResult(header, records, recordErrors, emptyRecords));
    }

    private static void Classify(
        RecordRead read,
        int recordNumber,
        int columnCount,
        List<CsvRecord> records,
        List<CsvRecordError> recordErrors,
        List<CsvEmptyRecord> emptyRecords)
    {
        if (read.Status == RecordStatus.StrayQuote)
        {
            recordErrors.Add(new CsvRecordError(
                recordNumber,
                read.StartLine,
                CsvRecordErrorCodes.StrayQuote,
                "A double quote appears inside an unquoted field."));
        }
        else if (read.Status == RecordStatus.TextAfterClosingQuote)
        {
            recordErrors.Add(new CsvRecordError(
                recordNumber,
                read.StartLine,
                CsvRecordErrorCodes.TextAfterClosingQuote,
                "A character other than a comma or a line break follows the closing quote of a quoted field."));
        }
        else if (read.IsEmpty)
        {
            emptyRecords.Add(new CsvEmptyRecord(recordNumber, read.StartLine));
        }
        else if (read.FieldCount != columnCount)
        {
            recordErrors.Add(new CsvRecordError(
                recordNumber,
                read.StartLine,
                CsvRecordErrorCodes.FieldCountMismatch,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The record has {read.FieldCount} fields but the header has {columnCount}.")));
        }
        else
        {
            records.Add(new CsvRecord(recordNumber, read.StartLine, read.Values));
        }
    }

    private static ImportFileError? CheckHeaderRead(RecordRead read, CsvLimits limits)
    {
        switch (read.Status)
        {
            case RecordStatus.UnclosedQuote:
                return UnclosedQuoteError(read, recordNumber: null);
            case RecordStatus.FieldTooLong:
                return FieldTooLongError(read, recordNumber: null, columnName: null, limits);
            case RecordStatus.StrayQuote:
            case RecordStatus.TextAfterClosingQuote:
                return new ImportFileError(
                    ImportFileErrorCode.MissingRequiredColumn,
                    "The header record could not be read because it contains a misplaced double quote.",
                    LineNumber: read.StartLine);
        }

        if (read.FieldCount > limits.MaxColumns)
        {
            return new ImportFileError(
                ImportFileErrorCode.TooManyColumns,
                $"The header has {read.FieldCount.ToString(CultureInfo.InvariantCulture)} columns, which is more than the limit of {limits.MaxColumns.ToString(CultureInfo.InvariantCulture)}.",
                Limit: limits.MaxColumns,
                Found: read.FieldCount);
        }

        return null;
    }

    private static ImportFileError? CheckDataRead(RecordRead read, int recordNumber, string[] names, CsvLimits limits)
    {
        return read.Status switch
        {
            RecordStatus.UnclosedQuote => UnclosedQuoteError(read, recordNumber),
            RecordStatus.FieldTooLong => FieldTooLongError(
                read,
                recordNumber,
                read.ErrorFieldIndex < names.Length ? names[read.ErrorFieldIndex] : null,
                limits),
            _ => null,
        };
    }

    private static ImportFileError? CheckColumns(string[] names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (!seen.Add(ShopifyColumns.Normalize(name)))
            {
                return new ImportFileError(
                    ImportFileErrorCode.DuplicateColumn,
                    $"The header names the column \"{name.Trim()}\" more than once.",
                    LineNumber: 1,
                    Column: name.Trim());
            }
        }

        string[] missing = ShopifyColumns.RequiredColumns
            .Where(required => !seen.Contains(ShopifyColumns.Normalize(required)))
            .ToArray();
        if (missing.Length > 0)
        {
            string list = string.Join(", ", missing);
            return new ImportFileError(
                ImportFileErrorCode.MissingRequiredColumn,
                $"The header lacks the required column(s): {list}.",
                LineNumber: 1,
                Column: list);
        }

        return null;
    }

    private static ImportFileError UnclosedQuoteError(RecordRead read, int? recordNumber)
    {
        return new ImportFileError(
            ImportFileErrorCode.UnclosedQuote,
            string.Create(
                CultureInfo.InvariantCulture,
                $"A quoted field that starts on line {read.ErrorLine} is never closed."),
            RecordNumber: recordNumber,
            LineNumber: read.ErrorLine);
    }

    private static ImportFileError FieldTooLongError(RecordRead read, int? recordNumber, string? columnName, CsvLimits limits)
    {
        string column = columnName?.Trim() ?? string.Create(CultureInfo.InvariantCulture, $"column {read.ErrorFieldIndex + 1}");
        return new ImportFileError(
            ImportFileErrorCode.FieldTooLong,
            string.Create(
                CultureInfo.InvariantCulture,
                $"A field in \"{column}\" is longer than {limits.MaxFieldLength} characters."),
            Limit: limits.MaxFieldLength,
            Found: (long)limits.MaxFieldLength + 1,
            RecordNumber: recordNumber,
            LineNumber: read.ErrorLine,
            Column: column);
    }

    private static ImportFileResult<CsvParseResult> Fail(
        ImportFileErrorCode code,
        string message,
        long? limit = null,
        long? found = null)
    {
        return ImportFileResult.Failure<CsvParseResult>(new ImportFileError(code, message, limit, found));
    }

    private enum RecordStatus
    {
        Ok,
        StrayQuote,
        TextAfterClosingQuote,
        UnclosedQuote,
        FieldTooLong,
    }

    private enum Terminator
    {
        Comma,
        EndOfRecord,
        EndOfText,
    }

    private readonly record struct FieldRead(
        RecordStatus Status,
        string? Value,
        bool IsEmpty,
        Terminator Terminator,
        int StartLine);

    private sealed record RecordRead(
        RecordStatus Status,
        IReadOnlyList<string?> Values,
        int FieldCount,
        bool IsEmpty,
        int StartLine,
        int ErrorFieldIndex,
        int ErrorLine);

    private sealed class Scanner
    {
        private readonly string _text;
        private readonly int _maxFieldLength;
        private readonly StringBuilder _field = new();
        private int _position;
        private int _line = 1;
        private int _length;
        private bool _store;

        public Scanner(string text, int maxFieldLength)
        {
            _text = text;
            _maxFieldLength = maxFieldLength;
        }

        public bool IsAtEnd => _position >= _text.Length;

        public RecordRead ReadRecord(bool[]? keep, int storeLimit)
        {
            int startLine = _line;
            var values = new List<string?>();
            RecordStatus status = RecordStatus.Ok;
            bool allEmpty = true;
            int fieldIndex = 0;
            while (true)
            {
                bool store = fieldIndex < storeLimit && (keep is null || (fieldIndex < keep.Length && keep[fieldIndex]));
                FieldRead field = ReadField(store);
                if (field.Status is RecordStatus.UnclosedQuote or RecordStatus.FieldTooLong)
                {
                    return new RecordRead(field.Status, values, fieldIndex, false, startLine, fieldIndex, field.StartLine);
                }

                if (field.Status != RecordStatus.Ok && status == RecordStatus.Ok)
                {
                    status = field.Status;
                }

                allEmpty &= field.IsEmpty;
                if (store)
                {
                    values.Add(field.Value);
                }

                fieldIndex++;
                if (field.Terminator != Terminator.Comma)
                {
                    break;
                }
            }

            return new RecordRead(status, values, fieldIndex, allEmpty, startLine, -1, -1);
        }

        private FieldRead ReadField(bool store)
        {
            _field.Clear();
            _length = 0;
            _store = store;
            int startLine = _line;
            RecordStatus status = RecordStatus.Ok;

            if (_position < _text.Length && _text[_position] == '"')
            {
                _position++;
                RecordStatus quoted = ReadQuoted();
                if (quoted != RecordStatus.Ok)
                {
                    return new FieldRead(quoted, null, false, Terminator.EndOfText, startLine);
                }

                status = SkipAfterClosingQuote();
            }
            else if (!ReadUnquoted(ref status))
            {
                return new FieldRead(RecordStatus.FieldTooLong, null, false, Terminator.EndOfText, startLine);
            }

            Terminator terminator = ConsumeTerminator();
            return new FieldRead(status, store ? _field.ToString() : null, _length == 0, terminator, startLine);
        }

        private RecordStatus ReadQuoted()
        {
            while (true)
            {
                if (_position >= _text.Length)
                {
                    return RecordStatus.UnclosedQuote;
                }

                char current = _text[_position];
                if (current == '"')
                {
                    if (_position + 1 < _text.Length && _text[_position + 1] == '"')
                    {
                        if (!Append('"'))
                        {
                            return RecordStatus.FieldTooLong;
                        }

                        _position += 2;
                        continue;
                    }

                    _position++;
                    return RecordStatus.Ok;
                }

                if (current == '\n')
                {
                    _line++;
                }

                if (!Append(current))
                {
                    return RecordStatus.FieldTooLong;
                }

                _position++;
            }
        }

        private RecordStatus SkipAfterClosingQuote()
        {
            RecordStatus status = RecordStatus.Ok;
            while (_position < _text.Length && !AtDelimiter())
            {
                status = RecordStatus.TextAfterClosingQuote;
                _position++;
            }

            return status;
        }

        private bool ReadUnquoted(ref RecordStatus status)
        {
            while (_position < _text.Length && !AtDelimiter())
            {
                char current = _text[_position];
                if (current == '"')
                {
                    status = RecordStatus.StrayQuote;
                }

                if (!Append(current))
                {
                    return false;
                }

                _position++;
            }

            return true;
        }

        private bool AtDelimiter()
        {
            char current = _text[_position];
            return current == ',' || current == '\n' || (current == '\r' && _position + 1 < _text.Length && _text[_position + 1] == '\n');
        }

        private Terminator ConsumeTerminator()
        {
            if (_position >= _text.Length)
            {
                return Terminator.EndOfText;
            }

            char current = _text[_position];
            if (current == ',')
            {
                _position++;
                return Terminator.Comma;
            }

            _position += current == '\r' ? 2 : 1;
            _line++;
            return Terminator.EndOfRecord;
        }

        private bool Append(char value)
        {
            _length++;
            if (_length > _maxFieldLength)
            {
                return false;
            }

            if (_store)
            {
                _field.Append(value);
            }

            return true;
        }
    }
}
