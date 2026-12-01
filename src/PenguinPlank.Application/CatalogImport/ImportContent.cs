using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// The stored, retained-column content of one preview: everything the planner needs to recompute the plan
/// without the original bytes. Record values are aligned to the retained columns only, so "Cost per item" and
/// every other non-retained cell are absent by construction (requirements 7.16 and 13.9).
/// </summary>
/// <param name="Columns">Every header text in file order. Only the names of non-retained columns are kept.</param>
/// <param name="IsRetained">For each column, whether its cell values were kept.</param>
/// <param name="Records">The accepted records, carrying retained cell values only, in file order.</param>
/// <param name="RecordErrors">The malformed records that the parser skipped.</param>
/// <param name="EmptyRecords">The records whose fields were all empty.</param>
public sealed record ImportContent(
    IReadOnlyList<string> Columns,
    IReadOnlyList<bool> IsRetained,
    IReadOnlyList<CsvRecord> Records,
    IReadOnlyList<CsvRecordError> RecordErrors,
    IReadOnlyList<CsvEmptyRecord> EmptyRecords)
{
    /// <summary>Captures the content of a parse result.</summary>
    /// <param name="parsed">The parse result, which already holds retained cell values only.</param>
    /// <returns>The content to store.</returns>
    public static ImportContent FromParseResult(CsvParseResult parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        return new ImportContent(
            parsed.Header.Columns,
            parsed.Header.IsRetained,
            parsed.Records,
            parsed.RecordErrors,
            parsed.EmptyRecords);
    }

    /// <summary>Rebuilds the parse result so the plan can be recomputed from stored content.</summary>
    /// <returns>The parse result.</returns>
    public CsvParseResult ToParseResult()
    {
        return new CsvParseResult(new CsvHeader(Columns, IsRetained), Records, RecordErrors, EmptyRecords);
    }
}
