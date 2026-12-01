namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The header record of a parsed CSV file and which of its columns were retained.</summary>
public sealed class CsvHeader
{
    /// <summary>Creates a header.</summary>
    /// <param name="columns">Every header text in file order, as read.</param>
    /// <param name="isRetained">For each column, whether the parser kept its cell values.</param>
    public CsvHeader(IReadOnlyList<string> columns, IReadOnlyList<bool> isRetained)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(isRetained);
        if (columns.Count != isRetained.Count)
        {
            throw new ArgumentException("Each column needs exactly one retained flag.", nameof(isRetained));
        }

        Columns = columns;
        IsRetained = isRetained;
        RetainedColumns = columns.Where((_, index) => isRetained[index]).ToArray();
        NotImportedColumns = columns.Where((_, index) => !isRetained[index]).ToArray();
    }

    /// <summary>Gets every header text in file order.</summary>
    public IReadOnlyList<string> Columns { get; }

    /// <summary>Gets, for each column in file order, whether its cell values were kept.</summary>
    public IReadOnlyList<bool> IsRetained { get; }

    /// <summary>Gets the retained header texts in file order. Record values are aligned to this list.</summary>
    public IReadOnlyList<string> RetainedColumns { get; }

    /// <summary>Gets the header texts of the columns that were discarded, in header order.</summary>
    public IReadOnlyList<string> NotImportedColumns { get; }
}
