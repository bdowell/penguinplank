using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 5 (requirements 2.7, 2.8, 2.9, 2.10, 4.14): <em>Header classification.</em> For any
/// header list with arbitrary case and surrounding whitespace, <see cref="CsvParser.Parse"/> rejects
/// the file if and only if two headers are equal after trimming and ignoring case, or the Handle,
/// Title, or Variant SKU column is missing (naming each missing column). Otherwise the not-imported
/// list equals the headers that are not retained columns, in header order, and two metafield
/// headers that share a leading name but differ in key are never duplicates. Weight and dimension
/// metafield columns are always not imported, and "Cost per item" is never retained. Pure value
/// test; no storage or application startup is needed.
/// </summary>
public sealed class ShopifyHeaderClassificationPropertyTests
{
    private const int Iterations = 500;

    private const int CaseModeCount = 3;

    private const int PaddingModeCount = 3;

    private const int PaddingShift = 3;

    private const int TrailingPaddingShift = 5;

    private const int SortKeyShift = 7;

    private const string CostPerItem = "Cost per item";

    /// <summary>Every distinct header the generator draws from, with its expected classification.</summary>
    private static readonly Column[] s_pool =
    [
        new(ShopifyColumns.Handle, IsRetained: true, IsMetafield: false),
        new(ShopifyColumns.Title, IsRetained: true, IsMetafield: false),
        new(ShopifyColumns.VariantSku, IsRetained: true, IsMetafield: false),
        new("Body (HTML)", IsRetained: true, IsMetafield: false),
        new("Type", IsRetained: true, IsMetafield: false),
        new("Status", IsRetained: true, IsMetafield: false),
        new("Option1 Name", IsRetained: true, IsMetafield: false),
        new("Option1 Value", IsRetained: true, IsMetafield: false),
        new("Option2 Name", IsRetained: true, IsMetafield: false),
        new("Option2 Value", IsRetained: true, IsMetafield: false),
        new("Option3 Name", IsRetained: true, IsMetafield: false),
        new("Option3 Value", IsRetained: true, IsMetafield: false),
        new("Variant Price", IsRetained: true, IsMetafield: false),
        new("Variant Barcodes", IsRetained: true, IsMetafield: false),
        new("Image Src", IsRetained: true, IsMetafield: false),
        new("Published", IsRetained: true, IsMetafield: false),
        new(CostPerItem, IsRetained: false, IsMetafield: false),
        new("Vendor", IsRetained: false, IsMetafield: false),
        new("Tags", IsRetained: false, IsMetafield: false),
        new("Variant Grams", IsRetained: false, IsMetafield: false),
        new("Variant Weight Unit", IsRetained: false, IsMetafield: false),
        new("SEO Title", IsRetained: false, IsMetafield: false),
        new("Material (product.metafields.custom.material)", IsRetained: false, IsMetafield: true),
        new("Material (product.metafields.custom.finish)", IsRetained: false, IsMetafield: true),
        new("Weight (product.metafields.custom.weight)", IsRetained: false, IsMetafield: true),
        new("Weight (variant.metafields.shopify.weight)", IsRetained: false, IsMetafield: true),
        new("Width (variant.metafields.shopify.width)", IsRetained: false, IsMetafield: true),
        new("Height (variant.metafields.shopify.height)", IsRetained: false, IsMetafield: true),
        new("Depth (variant.metafields.shopify.depth)", IsRetained: false, IsMetafield: true),
    ];

    private static readonly string[] s_requiredNames =
        [ShopifyColumns.Handle, ShopifyColumns.Title, ShopifyColumns.VariantSku];

    /// <summary>
    /// One packed integer per pool entry: bit 0 includes it, then a case mode, leading and trailing
    /// padding, and a sort key that shuffles the header order.
    /// </summary>
    private static readonly Gen<Scenario> s_genScenario =
        Gen.Select(
            Gen.Int[0, int.MaxValue].List[s_pool.Length, s_pool.Length],
            Gen.Int[0, s_pool.Length],
            Gen.Int[0, int.MaxValue])
        .Select(parts => BuildScenario(parts.Item1, parts.Item2, parts.Item3));

    /// <summary>A pool entry with an arbitrary case and padding variation.</summary>
    private static readonly Gen<(Column Column, string Text)> s_genDecorated =
        Gen.Select(Gen.Int[0, s_pool.Length - 1], Gen.Int[0, int.MaxValue])
        .Select(parts => (s_pool[parts.Item1], Decorate(s_pool[parts.Item1].Name, parts.Item2)));

    // Feature: catalog-csv-import, Property 5: Header classification
    [Fact]
    public void Parse_AnyHeaderList_RejectsDuplicatesAndMissingRequiredOtherwiseListsNotImported()
    {
        s_genScenario.Sample(
            scenario =>
            {
                ImportFileResult<CsvParseResult> result =
                    CsvParser.Parse(scenario.Text, CsvLimits.Default, ShopifyColumns.IsRetained);

                string[] missing = s_requiredNames
                    .Where(name => !scenario.Columns.Any(column => column.Name == name))
                    .ToArray();

                if (scenario.HasDuplicate || missing.Length > 0)
                {
                    Assert.False(result.IsSuccess);
                    if (!scenario.HasDuplicate)
                    {
                        Assert.Equal(ImportFileErrorCode.MissingRequiredColumn, result.Error.Code);
                    }
                    else if (missing.Length == 0)
                    {
                        Assert.Equal(ImportFileErrorCode.DuplicateColumn, result.Error.Code);
                    }

                    if (missing.Length > 0 && !scenario.HasDuplicate)
                    {
                        foreach (string name in missing)
                        {
                            Assert.Contains(name, result.Error.Message, StringComparison.Ordinal);
                        }
                    }

                    return;
                }

                Assert.True(result.IsSuccess);
                CsvHeader header = result.Value.Header;
                Assert.Equal(scenario.Headers, header.Columns);

                string[] expectedNotImported = scenario.Headers
                    .Where((_, index) => !scenario.Columns[index].IsRetained)
                    .ToArray();
                string[] expectedRetained = scenario.Headers
                    .Where((_, index) => scenario.Columns[index].IsRetained)
                    .ToArray();
                Assert.Equal(expectedNotImported, header.NotImportedColumns);
                Assert.Equal(expectedRetained, header.RetainedColumns);
                Assert.DoesNotContain(
                    header.RetainedColumns,
                    column => ShopifyColumns.Normalize(column) == ShopifyColumns.Normalize(CostPerItem));

                foreach (string metafieldHeader in scenario.Headers.Where((_, index) => scenario.Columns[index].IsMetafield))
                {
                    Assert.Contains(metafieldHeader, header.NotImportedColumns);
                }

                Assert.All(result.Value.Records, record => Assert.Equal(expectedRetained.Length, record.Values.Count));
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 5: Header classification
    [Fact]
    public void Classify_AnyHeaderCaseAndPadding_MatchesExpectedClassification()
    {
        s_genDecorated.Sample(
            input =>
            {
                Assert.Equal(input.Column.IsRetained, ShopifyColumns.IsRetained(input.Text));
                Assert.Equal(input.Column.IsMetafield, ShopifyColumns.IsMetafield(input.Text));
                if (input.Column.IsMetafield)
                {
                    Assert.False(ShopifyColumns.IsRetained(input.Text));
                }
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 5: Header classification
    [Fact]
    public void IsRetained_CostPerItemInAnyCaseAndPadding_IsNeverRetained()
    {
        Gen.Int[0, int.MaxValue].Sample(
            variation =>
            {
                string header = Decorate(CostPerItem, variation);

                Assert.False(ShopifyColumns.IsRetained(header));
                Assert.False(ShopifyColumns.IsMetafield(header));
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 5: Header classification
    [Fact]
    public void Parse_MetafieldHeadersSharingLeadingNameWithDifferentKeys_AreNotDuplicates()
    {
        Gen.Int[0, int.MaxValue].Sample(
            variation =>
            {
                string first = Decorate("Material (product.metafields.custom.material)", variation);
                string second = Decorate("Material (product.metafields.custom.finish)", variation >> 4);
                string text = $"Handle,Title,Variant SKU,{first},{second}\r\nh,t,s,a,b\r\n";

                ImportFileResult<CsvParseResult> result =
                    CsvParser.Parse(text, CsvLimits.Default, ShopifyColumns.IsRetained);

                Assert.True(result.IsSuccess);
                Assert.Equal([first, second], result.Value.Header.NotImportedColumns);
            },
            iter: Iterations);
    }

    private static Scenario BuildScenario(List<int> packed, int duplicateIndex, int duplicateVariation)
    {
        var selected = new List<(Column Column, string Text, int SortKey)>();
        for (int index = 0; index < packed.Count; index++)
        {
            if ((packed[index] & 1) == 0)
            {
                continue;
            }

            selected.Add((s_pool[index], Decorate(s_pool[index].Name, packed[index] >> 1), packed[index] >> SortKeyShift));
        }

        List<(Column Column, string Text, int SortKey)> ordered = selected.OrderBy(entry => entry.SortKey).ToList();
        bool hasDuplicate = false;
        if (duplicateIndex < s_pool.Length)
        {
            Column target = s_pool[duplicateIndex];
            if (ordered.Any(entry => entry.Column == target))
            {
                ordered.Add((target, Decorate(target.Name, duplicateVariation), 0));
                hasDuplicate = true;
            }
        }

        string[] headers = ordered.Select(entry => entry.Text).ToArray();
        string row = string.Join(',', headers.Select(_ => "v"));
        string text = string.Join(',', headers) + "\r\n" + row + "\r\n";
        return new Scenario(ordered.Select(entry => entry.Column).ToArray(), headers, hasDuplicate, text);
    }

    /// <summary>Applies one of three letter cases and 0 to 2 spaces or tabs on each side.</summary>
    private static string Decorate(string name, int variation)
    {
        string cased = (variation % CaseModeCount) switch
        {
            0 => name,
            1 => name.ToUpperInvariant(),
            _ => name.ToLowerInvariant(),
        };
        int leading = (variation >> PaddingShift) % PaddingModeCount;
        int trailing = (variation >> TrailingPaddingShift) % PaddingModeCount;
        return new string(' ', leading) + cased + new string('\t', trailing);
    }

    private sealed record Column(string Name, bool IsRetained, bool IsMetafield);

    private sealed record Scenario(
        Column[] Columns,
        string[] Headers,
        bool HasDuplicate,
        string Text);
}
