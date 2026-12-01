using System.Text;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Formats a <see cref="CsvTable"/> as CSV text with a comma delimiter and CRLF record delimiters.
/// Formula neutralization is an explicit option: the plain writer round-trips through
/// <see cref="CsvParser"/>, and only output meant for a spreadsheet (the error report) turns it on.
/// </summary>
public static class CsvWriter
{
    private const char Quote = '\'';
    private const string RecordDelimiter = "\r\n";

    private static readonly char[] s_charactersRequiringQuotes = [',', '"', '\r', '\n'];
    private static readonly char[] s_formulaStartCharacters = ['=', '+', '-', '@', '\t', '\r'];

    /// <summary>Formats <paramref name="table"/>.</summary>
    /// <param name="table">The header and records. Every record must have one value per header column.</param>
    /// <param name="neutralizeFormulas">
    /// When <see langword="true"/>, every field (header texts included) that begins with <c>=</c>, <c>+</c>,
    /// <c>-</c>, <c>@</c>, a tab, or a CR is prefixed with a single quote. When <see langword="false"/>,
    /// parsing the output returns the original table.
    /// </param>
    /// <returns>The CSV text, with each record, the header included, ending in CRLF.</returns>
    public static string Format(CsvTable table, bool neutralizeFormulas)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(table.Header);
        ArgumentNullException.ThrowIfNull(table.Records);

        var builder = new StringBuilder();
        AppendRecord(builder, table.Header, neutralizeFormulas);
        foreach (IReadOnlyList<string> record in table.Records)
        {
            if (record is null || record.Count != table.Header.Count)
            {
                throw new ArgumentException("Every record needs exactly one value per header column.", nameof(table));
            }

            AppendRecord(builder, record, neutralizeFormulas);
        }

        return builder.ToString();
    }

    /// <summary>Prefixes a single quote to <paramref name="field"/> when a spreadsheet could read it as a formula.</summary>
    /// <param name="field">The text field.</param>
    /// <returns>The field with a leading quote when it begins with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, a tab, or a CR; otherwise the field unchanged.</returns>
    public static string Neutralize(string field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Length > 0 && Array.IndexOf(s_formulaStartCharacters, field[0]) >= 0
            ? Quote + field
            : field;
    }

    private static void AppendRecord(StringBuilder builder, IReadOnlyList<string> fields, bool neutralizeFormulas)
    {
        for (int index = 0; index < fields.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            string field = fields[index] ?? throw new ArgumentException("A field cannot be null.", nameof(fields));
            AppendField(builder, neutralizeFormulas ? Neutralize(field) : field);
        }

        builder.Append(RecordDelimiter);
    }

    private static void AppendField(StringBuilder builder, string field)
    {
        if (field.IndexOfAny(s_charactersRequiringQuotes) < 0)
        {
            builder.Append(field);
            return;
        }

        builder.Append('"').Append(field.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
    }
}
