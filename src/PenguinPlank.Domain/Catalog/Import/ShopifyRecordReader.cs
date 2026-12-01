namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>Projects parsed CSV records onto typed Shopify records.</summary>
public static class ShopifyRecordReader
{
    private const int OptionCount = 3;

    private static readonly string[] s_optionNameHeaders = ["Option1 Name", "Option2 Name", "Option3 Name"];
    private static readonly string[] s_optionValueHeaders = ["Option1 Value", "Option2 Value", "Option3 Value"];

    /// <summary>Reads every record of a parse result, in file order.</summary>
    /// <param name="parsed">The parse result. Its records carry retained columns only.</param>
    /// <returns>One typed record per parsed record, preserving Record_Number and Line_Number.</returns>
    public static IReadOnlyList<ShopifyRecord> Read(CsvParseResult parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);

        Dictionary<string, int> indexByColumn = IndexRetainedColumns(parsed.Header.RetainedColumns);
        int handle = IndexOf(indexByColumn, ShopifyColumns.Handle);
        int title = IndexOf(indexByColumn, ShopifyColumns.Title);
        int body = IndexOf(indexByColumn, "Body (HTML)");
        int type = IndexOf(indexByColumn, "Type");
        int status = IndexOf(indexByColumn, "Status");
        int[] optionNames = s_optionNameHeaders.Select(header => IndexOf(indexByColumn, header)).ToArray();
        int[] optionValues = s_optionValueHeaders.Select(header => IndexOf(indexByColumn, header)).ToArray();
        int sku = IndexOf(indexByColumn, ShopifyColumns.VariantSku);
        int price = IndexOf(indexByColumn, "Variant Price");
        int barcodes = IndexOf(indexByColumn, "Variant Barcodes");
        int image = IndexOf(indexByColumn, "Image Src");
        int published = IndexOf(indexByColumn, "Published");

        var records = new List<ShopifyRecord>(parsed.Records.Count);
        foreach (CsvRecord record in parsed.Records)
        {
            IReadOnlyList<string?> values = record.Values;
            records.Add(new ShopifyRecord(
                record.RecordNumber,
                record.LineNumber,
                Cell(values, handle),
                Cell(values, title),
                Cell(values, body),
                Cell(values, type),
                Cell(values, status),
                Cells(values, optionNames),
                Cells(values, optionValues),
                Cell(values, sku),
                Cell(values, price),
                Cell(values, barcodes),
                Cell(values, image),
                Cell(values, published)));
        }

        return records;
    }

    private static Dictionary<string, int> IndexRetainedColumns(IReadOnlyList<string> retainedColumns)
    {
        var indexByColumn = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int index = 0; index < retainedColumns.Count; index++)
        {
            indexByColumn.TryAdd(ShopifyColumns.Normalize(retainedColumns[index]), index);
        }

        return indexByColumn;
    }

    private static int IndexOf(Dictionary<string, int> indexByColumn, string header)
    {
        return indexByColumn.TryGetValue(ShopifyColumns.Normalize(header), out int index) ? index : -1;
    }

    private static string? Cell(IReadOnlyList<string?> values, int index)
    {
        return index >= 0 && index < values.Count ? values[index] : null;
    }

    private static string?[] Cells(IReadOnlyList<string?> values, int[] indexes)
    {
        var cells = new string?[OptionCount];
        for (int position = 0; position < OptionCount; position++)
        {
            cells[position] = Cell(values, indexes[position]);
        }

        return cells;
    }
}
