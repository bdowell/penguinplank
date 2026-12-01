using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 8 (requirements 3.8, 3.9), <em>Duplicate detection</em>. Records are rendered with SKUs and option
/// values drawn from small pools so collisions are common. The set of flagged records is compared with an
/// independent count of shared normalized values. No storage or application startup is needed.
/// </summary>
public sealed partial class ImportDuplicateDetectionPropertyTests
{
    private const int Iterations = 300;

    private const string Header = "Handle,Title,Body (HTML),Type,Status,Option1 Name,Option1 Value,Variant SKU,Variant Price\r\n";

    private static readonly ImportOptions s_options = new("Shopify", "test-shop", "each");

    // A variant is (SKU pool index, SKU is upper case, option value pool index).
    private static readonly Gen<(int Sku, bool IsUpper, int Option)> s_genVariant =
        Gen.Select(Gen.Int[0, 5], Gen.Bool, Gen.Int[0, 2], (sku, isUpper, option) => (sku, isUpper, option));

    private static readonly Gen<(bool IsArchived, List<(int Sku, bool IsUpper, int Option)> Variants)> s_genProduct =
        Gen.Select(Gen.Bool, s_genVariant.List[1, 4], (isArchived, variants) => (isArchived, variants));

    private static readonly Gen<(bool IncludeArchived, List<(bool IsArchived, List<(int Sku, bool IsUpper, int Option)> Variants)> Products)> s_genFile =
        Gen.Select(Gen.Bool, s_genProduct.List[1, 4], (includeArchived, products) => (includeArchived, products));

    [Fact]
    public void Map_SharedSku_FlagsExactlyTheSharingRecordsAndNamesTheOthers()
    {
        s_genFile.Sample(
            file =>
            {
                List<Entry> entries = BuildEntries(file.Products);
                ImportCandidates candidates = Map(entries, file.IncludeArchived);

                List<Entry> compared = Compared(entries, file.IncludeArchived);
                AssertFlags(
                    entries,
                    compared,
                    candidates,
                    ImportMessageCodes.SkuDuplicateInFile,
                    entry => entry.Sku.ToLowerInvariant());
            },
            iter: Iterations);
    }

    [Fact]
    public void Map_SharedOptionSetWithinHandle_FlagsExactlyTheSharingRecordsAndNamesTheOthers()
    {
        s_genFile.Sample(
            file =>
            {
                List<Entry> entries = BuildEntries(file.Products);
                ImportCandidates candidates = Map(entries, file.IncludeArchived);

                List<Entry> compared = Compared(entries, file.IncludeArchived);
                AssertFlags(
                    entries,
                    compared,
                    candidates,
                    ImportMessageCodes.OptionSetDuplicate,
                    entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Product}|{entry.Option.ToLowerInvariant()}"));
            },
            iter: Iterations);
    }

    [Fact]
    public void Map_ArchivedHandleNotIncluded_TakesNoPartInDuplicateComparison()
    {
        s_genFile.Sample(
            file =>
            {
                List<Entry> entries = BuildEntries(file.Products);
                ImportCandidates candidates = Map(entries, includeArchived: false);

                RecordDisposition[] records = candidates.Records.OrderBy(record => record.RecordNumber).ToArray();
                foreach (Entry entry in entries.Where(entry => entry.IsArchived))
                {
                    Assert.DoesNotContain(
                        records[entry.Index].Messages,
                        message => message.Code is ImportMessageCodes.SkuDuplicateInFile or ImportMessageCodes.OptionSetDuplicate);
                }

                // Other records are never flagged because of an archived record.
                List<Entry> active = entries.Where(entry => !entry.IsArchived).ToList();
                foreach (Entry entry in active)
                {
                    bool sharesSku = active.Any(other => other.Index != entry.Index
                        && string.Equals(other.Sku, entry.Sku, StringComparison.OrdinalIgnoreCase));
                    Assert.Equal(
                        sharesSku,
                        records[entry.Index].Messages.Any(message => message.Code == ImportMessageCodes.SkuDuplicateInFile));
                }
            },
            iter: Iterations);
    }

    private static void AssertFlags(
        List<Entry> entries,
        List<Entry> compared,
        ImportCandidates candidates,
        string code,
        Func<Entry, string> normalizedValue)
    {
        RecordDisposition[] records = candidates.Records.OrderBy(record => record.RecordNumber).ToArray();
        Assert.Equal(entries.Count, records.Length);

        foreach (Entry entry in entries)
        {
            ImportMessage[] flags = records[entry.Index].Messages.Where(message => message.Code == code).ToArray();
            List<Entry> others = compared
                .Where(other => other.Index != entry.Index && normalizedValue(other) == normalizedValue(entry))
                .ToList();
            bool isCompared = compared.Any(candidate => candidate.Index == entry.Index);

            if (!isCompared || others.Count == 0)
            {
                Assert.Empty(flags);
                continue;
            }

            ImportMessage flag = Assert.Single(flags);
            Match match = RecordNumbersPattern().Match(flag.Description);
            Assert.True(match.Success, flag.Description);
            long[] named = match.Groups[1].Value
                .Split(", ", StringSplitOptions.None)
                .Select(number => long.Parse(number, CultureInfo.InvariantCulture))
                .Order()
                .ToArray();
            long[] expected = others.Select(other => (long)records[other.Index].RecordNumber).Order().ToArray();
            Assert.Equal(expected, named);
        }
    }

    private static List<Entry> Compared(List<Entry> entries, bool includeArchived)
    {
        return entries.Where(entry => includeArchived || !entry.IsArchived).ToList();
    }

    private static List<Entry> BuildEntries(List<(bool IsArchived, List<(int Sku, bool IsUpper, int Option)> Variants)> products)
    {
        var entries = new List<Entry>();
        for (int product = 0; product < products.Count; product++)
        {
            foreach ((int sku, bool isUpper, int option) in products[product].Variants)
            {
                string skuText = string.Create(CultureInfo.InvariantCulture, $"sku-{sku}");
                string optionText = string.Create(CultureInfo.InvariantCulture, $"Wood{option}");
                entries.Add(new Entry(
                    entries.Count,
                    product,
                    products[product].IsArchived,
                    isUpper ? skuText.ToUpperInvariant() : skuText,
                    isUpper ? optionText.ToUpperInvariant() : optionText));
            }
        }

        return entries;
    }

    private static ImportCandidates Map(List<Entry> entries, bool includeArchived)
    {
        var builder = new StringBuilder(Header);
        var seenProducts = new HashSet<int>();
        foreach (Entry entry in entries)
        {
            string handle = string.Create(CultureInfo.InvariantCulture, $"handle-{entry.Product}");
            if (seenProducts.Add(entry.Product))
            {
                string title = string.Create(CultureInfo.InvariantCulture, $"Title {entry.Product}");
                string status = entry.IsArchived ? "archived" : "active";
                builder.Append(string.Join(',', handle, title, string.Empty, "Boards", status, "Wood", entry.Option, entry.Sku, "10.00"));
            }
            else
            {
                builder.Append(string.Join(',', handle, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, entry.Option, entry.Sku, string.Empty));
            }

            builder.Append("\r\n");
        }

        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(builder.ToString(), CsvLimits.Default, ShopifyColumns.IsRetained);
        Assert.True(parsed.IsSuccess, parsed.IsSuccess ? null : parsed.Error.Message);
        return ImportCandidateMapper.Map(ShopifyRecordReader.Read(parsed.Value), parsed.Value, s_options, includeArchived);
    }

    [GeneratedRegex(@"record (\d+(?:, \d+)*)", RegexOptions.CultureInvariant)]
    private static partial Regex RecordNumbersPattern();

    /// <summary>One rendered record. Records of one product are contiguous; the first of a product carries its values.</summary>
    private sealed record Entry(int Index, int Product, bool IsArchived, string Sku, string Option);
}
