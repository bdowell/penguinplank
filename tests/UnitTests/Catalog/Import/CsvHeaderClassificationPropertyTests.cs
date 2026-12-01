using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 5 (requirements 2.7, 2.8, 2.9, 2.10, 4.14): <em>Header classification.</em> For any header
/// list with arbitrary case and surrounding whitespace, <see cref="CsvParser.Parse"/> rejects the file
/// if and only if two headers are equal after trimming and ignoring case, or the Handle, Title, or
/// Variant SKU column is missing (naming each missing column). Otherwise the not-imported list is the
/// headers that are not retained columns, in header order. Metafield headers that share a leading name
/// but differ in key are never duplicates, and weight and dimension metafield columns are always
/// not imported. Pure value test; no storage or application startup is needed.
/// </summary>
public sealed class CsvHeaderClassificationPropertyTests
{
    private const int Iterations = 300;

    private const int StyleLimit = 1_000_000;

    private const int CaseVariants = 3;

    private const int MaximumPadding = 3;

    private const string DataCell = "x";

    /// <summary>One scenario in this many gets an injected duplicate header.</summary>
    private const int DuplicateChance = 4;

    private static readonly string[] s_measurementMetafieldKeys =
    [
        "metafields.custom.weight", "metafields.custom.length", "metafields.custom.width", "metafields.custom.height",
    ];

    private static readonly string[] s_required = ["Handle", "Title", "Variant SKU"];

    private static readonly string[] s_retainedOptional =
    [
        "Body (HTML)", "Type", "Status", "Option1 Name", "Option1 Value", "Option2 Name", "Option2 Value",
        "Option3 Name", "Option3 Value", "Variant Price", "Variant Barcodes", "Image Src", "Published",
    ];

    private static readonly string[] s_notRetained =
    [
        "Vendor", "Cost per item", "Tags", "Variant Grams",
        "Weight (product.metafields.custom.weight)", "Weight (variant.metafields.custom.weight)",
        "Length (product.metafields.custom.length)", "Width (variant.metafields.custom.width)",
        "Height (product.metafields.custom.height)",
        "Color (product.metafields.shopify.color)", "Color (product.metafields.custom.color)",
    ];

    private static readonly string[] s_pool = [.. s_required, .. s_retainedOptional, .. s_notRetained];

    private static readonly HashSet<string> s_retainedNormalized =
        new(s_required.Concat(s_retainedOptional).Select(name => name.ToUpperInvariant()), StringComparer.Ordinal);

    private static readonly Gen<Scenario> s_genScenario =
        Gen.Select(
            Gen.Bool.List[s_pool.Length, s_pool.Length],
            Gen.Int[0, StyleLimit].List[s_pool.Length, s_pool.Length],
            Gen.Int[0, StyleLimit].List[s_pool.Length, s_pool.Length],
            Gen.Int[0, DuplicateChance - 1].Select(Gen.Int[0, StyleLimit], Gen.Int[0, StyleLimit], Gen.Int[0, StyleLimit]))
        .Select(parts => BuildScenario(
            parts.Item1,
            parts.Item2,
            parts.Item3,
            (parts.Item4.Item1 == 0 ? parts.Item4.Item2 : -1, parts.Item4.Item3, parts.Item4.Item4)));

    // Feature: catalog-csv-import, Property 5: Header classification
    [Fact]
    public void Parse_AnyHeaderList_RejectsOnlyDuplicatesOrMissingRequiredAndListsNotImportedInOrder()
    {
        s_genScenario.Sample(
            scenario =>
            {
                ImportFileResult<CsvParseResult> result = CsvParser.Parse(scenario.Text, CsvLimits.Default, ShopifyColumns.IsRetained);

                if (scenario.HasDuplicate)
                {
                    Assert.False(result.IsSuccess);
                    Assert.Equal(ImportFileErrorCode.DuplicateColumn, result.Error.Code);
                    return;
                }

                if (scenario.Missing.Count > 0)
                {
                    Assert.False(result.IsSuccess);
                    Assert.Equal(ImportFileErrorCode.MissingRequiredColumn, result.Error.Code);
                    Assert.Equal(string.Join(", ", scenario.Missing), result.Error.Column);
                    foreach (string missing in scenario.Missing)
                    {
                        Assert.Contains(missing, result.Error.Message, StringComparison.Ordinal);
                    }

                    return;
                }

                Assert.True(result.IsSuccess);
                Assert.Equal(scenario.ExpectedNotImported, result.Value.Header.NotImportedColumns);
                Assert.Equal(
                    scenario.Headers.Where(name => s_retainedNormalized.Contains(name.Trim().ToUpperInvariant())).ToArray(),
                    result.Value.Header.RetainedColumns);
                Assert.All(
                    scenario.Headers.Where(IsMeasurementMetafield),
                    name => Assert.Contains(name, result.Value.Header.NotImportedColumns));
            },
            iter: Iterations);
    }

    private static Scenario BuildScenario(
        List<bool> included,
        List<int> styles,
        List<int> orderKeys,
        (int DuplicateOf, int DuplicateStyle, int DuplicateKey) duplicate)
    {
        var entries = new List<(string Name, int Key)>();
        for (int index = 0; index < s_pool.Length; index++)
        {
            // The first non-required entry is always kept so the header record is never empty.
            if (included[index] || index == s_required.Length)
            {
                entries.Add((Decorate(s_pool[index], styles[index]), orderKeys[index]));
            }
        }

        bool hasDuplicate = duplicate.DuplicateOf >= 0 && entries.Count > 0;
        if (hasDuplicate)
        {
            // The copy differs only in case and surrounding whitespace, so it is a duplicate after normalization.
            string source = entries[duplicate.DuplicateOf % entries.Count].Name.Trim();
            entries.Add((Decorate(source, duplicate.DuplicateStyle), duplicate.DuplicateKey));
        }

        string[] headers = entries.OrderBy(entry => entry.Key).Select(entry => entry.Name).ToArray();
        HashSet<string> present = new(headers.Select(name => name.Trim().ToUpperInvariant()), StringComparer.Ordinal);
        List<string> missing = s_required.Where(name => !present.Contains(name.ToUpperInvariant())).ToList();
        string[] expectedNotImported = headers.Where(name => !s_retainedNormalized.Contains(name.Trim().ToUpperInvariant())).ToArray();
        string text = string.Join(',', headers) + "\n" + string.Join(',', headers.Select(_ => DataCell));
        return new Scenario(text, headers, hasDuplicate, missing, expectedNotImported);
    }

    private static bool IsMeasurementMetafield(string header)
    {
        return s_measurementMetafieldKeys.Any(key => header.Contains(key, StringComparison.OrdinalIgnoreCase));
    }

    private static string Decorate(string name, int style)
    {
        string cased = (style % CaseVariants) switch
        {
            0 => name,
            1 => name.ToUpperInvariant(),
            _ => name.ToLowerInvariant(),
        };
        int left = style / CaseVariants % MaximumPadding;
        int right = style / (CaseVariants * MaximumPadding) % MaximumPadding;
        return new string(' ', left) + cased + new string(' ', right);
    }

    private sealed record Scenario(
        string Text,
        string[] Headers,
        bool HasDuplicate,
        List<string> Missing,
        string[] ExpectedNotImported);
}
