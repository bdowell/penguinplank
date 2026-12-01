using System.Globalization;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Builds the downloadable error report from a plan. The report carries only the Row_Message fields plus the source
/// Handle and SKU; the offending value of a price message is already part of that message's description.
/// Requirements 5.3, 5.4, 5.5.
/// </summary>
public static class ImportReportBuilder
{
    private static readonly string[] s_header =
    [
        "Record_Number",
        "Line_Number",
        "Handle",
        "SKU",
        "Severity",
        "Code",
        "Column",
        "Description",
    ];

    /// <summary>Creates one report row per Row_Message, in file order then message order.</summary>
    /// <param name="plan">The plan whose messages are reported.</param>
    /// <returns>The table. The caller writes it with formula neutralization enabled.</returns>
    public static CsvTable Build(ImportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var records = new List<IReadOnlyList<string>>();
        foreach (ImportPlanRow row in plan.Rows)
        {
            foreach (ImportMessage message in row.Messages)
            {
                records.Add(
                [
                    message.RecordNumber.ToString(CultureInfo.InvariantCulture),
                    message.LineNumber.ToString(CultureInfo.InvariantCulture),
                    row.Handle ?? string.Empty,
                    row.Sku ?? string.Empty,
                    message.Severity.ToString(),
                    message.Code,
                    message.Column ?? string.Empty,
                    message.Description,
                ]);
            }
        }

        return new CsvTable(s_header, records);
    }
}
