using System.Collections.Concurrent;
using System.Text;
using CsCheck;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using UnitTests.CatalogImport.Generators;

namespace UnitTests.CatalogImport;

/// <summary>
/// Property 11 (requirements 3.10, 3.11, 5.1, 5.6, 7.6): <em>Plan accounting and message shape.</em> For any file,
/// catalog, and decisions, the plan has exactly one row per file record in file order, the outcome and severity counts
/// equal the grouping of rows and messages, every message carries its location, severity, stable code, and description,
/// filtering by outcome or severity returns exactly the matching rows in file order, and archived Handles are Skipped
/// unless archived products are included, in which case they are planned like any other Handle.
/// </summary>
/// <remarks>
/// The generated files start from the multi-row product definitions of <see cref="ShopifyFileGenerators"/> and the
/// catalogs of <see cref="CatalogGenerators"/>. Per record they add a blank SKU, an invalid price, an empty record, an
/// image-only record, or a malformed record, and per Handle an archived or unrecognized Status. The test needs no
/// storage or application startup.
/// </remarks>
public sealed class ImportPlanAccountingPropertyTests
{
    private const int Iterations = 300;

    // 0 to 5 leave the record clean, so most records stay valid.
    private const int MutationKindCount = 10;
    private const int BlankSkuMutation = 6;
    private const int InvalidPriceMutation = 7;
    private const int EmptyRecordMutation = 8;
    private const int ImageOnlyMutation = 9;

    private const int MutationSlots = 20;
    private const int StatusSlots = 4;
    private const int MaskBits = 31;
    private const int MaximumRecordNumber = 40;
    private const string MalformedLine = "broken,line";
    private const string ImageUrl = "https://example.test/image.png";
    private const string ImageColumn = "Image Src";

    private static readonly ImportOptions s_options = new("Shopify", "test-shop", "each");

    private static readonly Gen<PlanCase> s_genCase = Gen.Select(
        CatalogGenerators.Scenario(),
        Gen.Int[0, MutationKindCount - 1].List[MutationSlots, MutationSlots],
        Gen.Int[0, 3].List[StatusSlots, StatusSlots],
        Gen.Int[0, int.MaxValue],
        Gen.Bool,
        Gen.Int[0, int.MaxValue],
        Gen.Int[0, int.MaxValue],
        (scenario, mutations, statuses, malformed, includeArchived, accept, decline) =>
            new PlanCase(scenario, mutations, statuses, malformed, includeArchived, accept, decline));

    // Feature: catalog-csv-import, Property 11: Plan accounting and message shape
    [Fact]
    public void Plan_AnyCase_SatisfiesAccountingAndMessageShape()
    {
        // Sample runs on several threads, so the observations are collected in a concurrent dictionary.
        var seen = new ConcurrentDictionary<string, bool>();

        s_genCase.Sample(
            generated =>
            {
                PlanRun run = Run(generated, generated.IncludeArchived);

                AssertOneRowPerRecordInFileOrder(run);
                AssertOutcomeCounts(run.Plan);
                AssertSeverityCounts(run.Plan);
                AssertMessageShape(run.Plan);
                AssertFilteringPreservesFileOrder(run.Plan);
                AssertArchivedSkippedWhenNotIncluded(Run(generated, includeArchived: false));
                AssertArchivedPlannedLikeActiveWhenIncluded(
                    Run(generated, includeArchived: true),
                    Run(generated, includeArchived: true, archivedAsActive: true));

                foreach (ImportPlanRow row in run.Plan.Rows)
                {
                    seen.TryAdd(row.Outcome.ToString(), true);
                    foreach (ImportMessage message in row.Messages)
                    {
                        seen.TryAdd(message.Code, true);
                    }
                }
            },
            iter: Iterations);

        // The generator must reach every outcome and the archived, image-only, and invalid-record paths.
        foreach (ImportRowOutcome outcome in Enum.GetValues<ImportRowOutcome>())
        {
            Assert.Contains(outcome.ToString(), seen.Keys);
        }

        Assert.Contains(ImportMessageCodes.ArchivedHandleSkipped, seen.Keys);
        Assert.Contains(ImportMessageCodes.ImageOnlyRecord, seen.Keys);
        Assert.Contains(ImportMessageCodes.CsvRecordEmpty, seen.Keys);
        Assert.Contains(ImportMessageCodes.CsvRecordInvalid, seen.Keys);
        Assert.Contains(ImportMessageCodes.PriceInvalid, seen.Keys);
        Assert.Contains(ImportMessageCodes.SkuRequired, seen.Keys);
    }

    private static void AssertOneRowPerRecordInFileOrder(PlanRun run)
    {
        Assert.Equal(Enumerable.Range(1, run.File.RecordCount), run.Plan.Rows.Select(row => row.RecordNumber));
        int[] lines = run.Plan.Rows.Select(row => row.LineNumber).ToArray();
        Assert.All(lines, line => Assert.True(line >= 2));
        Assert.Equal(lines.OrderBy(line => line), lines);
        Assert.Equal(lines.Length, lines.Distinct().Count());
    }

    private static void AssertOutcomeCounts(ImportPlan plan)
    {
        Assert.Equal(Enum.GetValues<ImportRowOutcome>().Order(), plan.OutcomeCounts.Keys.Order());
        Assert.Equal(plan.Rows.Count, plan.OutcomeCounts.Values.Sum());
        foreach (ImportRowOutcome outcome in Enum.GetValues<ImportRowOutcome>())
        {
            Assert.Equal(plan.Rows.Count(row => row.Outcome == outcome), plan.OutcomeCounts[outcome]);
        }
    }

    private static void AssertSeverityCounts(ImportPlan plan)
    {
        ImportMessage[] messages = plan.Rows.SelectMany(row => row.Messages).ToArray();

        Assert.Equal(Enum.GetValues<ImportSeverity>().Order(), plan.SeverityCounts.Keys.Order());
        Assert.Equal(messages.Length, plan.SeverityCounts.Values.Sum());
        foreach (ImportSeverity severity in Enum.GetValues<ImportSeverity>())
        {
            Assert.Equal(messages.Count(message => message.Severity == severity), plan.SeverityCounts[severity]);
        }
    }

    private static void AssertMessageShape(ImportPlan plan)
    {
        foreach (ImportPlanRow row in plan.Rows)
        {
            Assert.All(
                row.Messages,
                message =>
                {
                    Assert.Equal(row.RecordNumber, message.RecordNumber);
                    Assert.Equal(row.LineNumber, message.LineNumber);
                    Assert.Contains(message.Code, ImportMessageCodes.All);
                    Assert.Equal(ImportMessageCodes.SeverityOf(message.Code), message.Severity);
                    Assert.False(string.IsNullOrWhiteSpace(message.Description));
                });
        }
    }

    private static void AssertFilteringPreservesFileOrder(ImportPlan plan)
    {
        foreach (ImportRowOutcome outcome in Enum.GetValues<ImportRowOutcome>())
        {
            int[] expected = Enumerable.Range(1, plan.Rows.Count)
                .Where(number => plan.Rows[number - 1].Outcome == outcome)
                .ToArray();
            int[] filtered = plan.Rows.Where(row => row.Outcome == outcome).Select(row => row.RecordNumber).ToArray();

            Assert.Equal(expected, filtered);
            Assert.Equal(plan.OutcomeCounts[outcome], filtered.Length);
        }

        foreach (ImportSeverity severity in Enum.GetValues<ImportSeverity>())
        {
            int[] expected = Enumerable.Range(1, plan.Rows.Count)
                .Where(number => plan.Rows[number - 1].Messages.Any(message => message.Severity == severity))
                .ToArray();
            int[] filtered = plan.Rows
                .Where(row => row.Messages.Any(message => message.Severity == severity))
                .Select(row => row.RecordNumber)
                .ToArray();

            Assert.Equal(expected, filtered);
        }
    }

    private static void AssertArchivedSkippedWhenNotIncluded(PlanRun run)
    {
        ImportPlanRow[] skipped = run.Plan.Rows
            .Where(row => row.Messages.Any(message => message.Code == ImportMessageCodes.ArchivedHandleSkipped))
            .ToArray();

        Assert.All(skipped, row => Assert.Equal(ImportRowOutcome.Skipped, row.Outcome));
        Assert.Equal(run.File.ArchivedRecords, skipped.Length);
        Assert.Equal(run.File.ArchivedRecords, run.Plan.SkippedArchivedRecords);
        Assert.Equal(run.File.ArchivedHandles, run.Plan.SkippedArchivedHandles);
        Assert.Equal(
            run.File.ArchivedHandles,
            skipped.Select(row => row.Handle!.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(run.File.ImageOnlyRecords, run.Plan.ImageOnlyRecords);
    }

    private static void AssertArchivedPlannedLikeActiveWhenIncluded(PlanRun archived, PlanRun active)
    {
        Assert.Equal(0, archived.Plan.SkippedArchivedRecords);
        Assert.Equal(0, archived.Plan.SkippedArchivedHandles);
        Assert.DoesNotContain(
            archived.Plan.Rows.SelectMany(row => row.Messages),
            message => message.Code == ImportMessageCodes.ArchivedHandleSkipped);
        Assert.Equal(active.Plan.Rows.Count, archived.Plan.Rows.Count);
        for (int index = 0; index < active.Plan.Rows.Count; index++)
        {
            ImportPlanRow expected = active.Plan.Rows[index];
            ImportPlanRow actual = archived.Plan.Rows[index];

            Assert.Equal(expected.Outcome, actual.Outcome);
            Assert.Equal(expected.ProductDisposition.Kind, actual.ProductDisposition.Kind);
            Assert.Equal(expected.Messages, actual.Messages);
        }
    }

    private static PlanRun Run(PlanCase generated, bool includeArchived, bool archivedAsActive = false)
    {
        BuiltFile file = BuildFile(generated, archivedAsActive);
        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(file.Text, CsvLimits.Default, ShopifyColumns.IsRetained);
        Assert.True(parsed.IsSuccess, parsed.IsSuccess ? null : parsed.Error.Message);
        ImportCandidates candidates = ImportCandidateMapper.Map(
            ShopifyRecordReader.Read(parsed.Value),
            parsed.Value,
            s_options,
            includeArchived);
        var decisions = new ImportDecisions(
            includeArchived,
            new Dictionary<string, TrackingMode>(),
            RecordNumbers(generated.AcceptMask),
            RecordNumbers(generated.DeclineMask),
            new Dictionary<int, bool>());

        ImportPlan plan = ImportPlanner.Plan(candidates, generated.Scenario.Facts, s_options, decisions);
        return new PlanRun(file, plan);
    }

    private static HashSet<int> RecordNumbers(int mask)
    {
        return Enumerable.Range(1, MaximumRecordNumber).Where(number => ((mask >> (number % MaskBits)) & 1) == 1).ToHashSet();
    }

    private static BuiltFile BuildFile(PlanCase generated, bool archivedAsActive)
    {
        string rendered = ShopifyFileGenerators.Render(generated.Scenario.Products, includeSentinels: false).Text;
        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(rendered, CsvLimits.Default, retain: null);
        Assert.True(parsed.IsSuccess);

        List<string> header = parsed.Value.Header.Columns.ToList();
        int handleColumn = header.IndexOf("Handle");
        int statusColumn = header.IndexOf("Status");
        int skuColumn = header.IndexOf("Variant SKU");
        int priceColumn = header.IndexOf("Variant Price");
        header.Add(ImageColumn);
        int imageColumn = header.Count - 1;

        List<string[]> records = parsed.Value.Records
            .Select(record => record.Values.Select(value => value ?? string.Empty).Append(string.Empty).ToArray())
            .ToList();

        int flat = 0;
        int archivedRecords = 0;
        int archivedHandles = 0;
        int imageOnly = 0;
        for (int product = 0; product < generated.Scenario.Products.Count; product++)
        {
            int statusCode = generated.Statuses[product];
            bool isArchived = statusCode is 1 or 3;
            archivedHandles += isArchived ? 1 : 0;
            for (int variant = 0; variant < generated.Scenario.Products[product].Variants.Count; variant++)
            {
                string[] record = records[flat];
                bool isFirst = variant == 0;
                if (isFirst)
                {
                    record[statusColumn] = StatusText(statusCode, archivedAsActive);
                }

                int mutation = generated.Mutations[flat];
                bool excluded = false;
                if (mutation == BlankSkuMutation)
                {
                    record[skuColumn] = string.Empty;
                }
                else if (mutation == InvalidPriceMutation)
                {
                    record[priceColumn] = "abc";
                }
                else if (mutation == EmptyRecordMutation && !isFirst)
                {
                    Array.Fill(record, string.Empty);
                    excluded = true;
                }
                else if (mutation == ImageOnlyMutation && !isFirst)
                {
                    string handle = record[handleColumn];
                    Array.Fill(record, string.Empty);
                    record[handleColumn] = handle;
                    record[imageColumn] = ImageUrl;
                    excluded = true;
                    imageOnly++;
                }

                archivedRecords += isArchived && !excluded ? 1 : 0;
                flat++;
            }
        }

        string text = Format(header, records, generated.MalformedMask, out int malformed);
        return new BuiltFile(text, records.Count + malformed, archivedRecords, archivedHandles, imageOnly);
    }

    private static string StatusText(int statusCode, bool archivedAsActive)
    {
        return statusCode switch
        {
            1 => archivedAsActive ? "active" : "archived",
            2 => "weird",
            3 => archivedAsActive ? "active" : "Archived",
            _ => "active",
        };
    }

    private static string Format(List<string> header, List<string[]> records, int malformedMask, out int malformed)
    {
        string[] lines = CsvWriter
            .Format(new CsvTable(header, records.Select(record => (IReadOnlyList<string>)record).ToList()), neutralizeFormulas: false)
            .Split("\r\n");

        // The last element is empty because every record, the header included, ends with CRLF.
        var builder = new StringBuilder();
        builder.Append(lines[0]).Append("\r\n");
        malformed = 0;
        for (int index = 0; index < records.Count; index++)
        {
            builder.Append(lines[index + 1]).Append("\r\n");
            if (((malformedMask >> index) & 1) == 1)
            {
                builder.Append(MalformedLine).Append("\r\n");
                malformed++;
            }
        }

        return builder.ToString();
    }

    private sealed record PlanCase(
        CatalogScenario Scenario,
        IReadOnlyList<int> Mutations,
        IReadOnlyList<int> Statuses,
        int MalformedMask,
        bool IncludeArchived,
        int AcceptMask,
        int DeclineMask);

    private sealed record BuiltFile(string Text, int RecordCount, int ArchivedRecords, int ArchivedHandles, int ImageOnlyRecords);

    private sealed record PlanRun(BuiltFile File, ImportPlan Plan);
}
