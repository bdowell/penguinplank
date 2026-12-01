using System.Collections.Concurrent;
using CsCheck;
using PenguinPlank.Domain.Catalog.Import;
using UnitTests.CatalogImport.Support;

namespace UnitTests.CatalogImport.Generators;

/// <summary>Example tests showing that each generator produces valid data, so property tests can rely on them.</summary>
public sealed class GeneratorExampleTests
{
    private const int Iterations = 100;

    private const int CoverageIterations = 300;

    private static readonly ImportOptions s_options = new("Shopify", "test-shop", "each");

    [Fact]
    public void CsvText_AnyGeneratedCase_ParsesBackToTheGeneratedTable()
    {
        CsvTextGenerators.Text().Sample(
            generated =>
            {
                ImportFileResult<CsvParseResult> result = CsvParser.Parse(generated.Text, CsvLimits.Default, retain: null);

                Assert.True(result.IsSuccess);
                Assert.Equal(generated.Table.Header, result.Value.Header.Columns);
                Assert.Empty(result.Value.RecordErrors);
                Assert.Equal(generated.Table.Records, result.Value.Records.Select(record => record.Values));
            },
            iter: Iterations);
    }

    [Fact]
    public void ShopifyFile_AnyGeneratedCase_KeepsSentinelsOutOfParsedRecords()
    {
        ShopifyFileGenerators.File().Sample(
            generated =>
            {
                ImportFileResult<CsvParseResult> result = CsvParser.Parse(generated.Text, CsvLimits.Default, ShopifyColumns.IsRetained);

                Assert.True(result.IsSuccess);
                Assert.Equal(generated.Products.Sum(product => product.Variants.Count), result.Value.Records.Count);
                Assert.Contains(generated.Sentinels, sentinel => sentinel.StartsWith(ShopifyFileGenerators.CostSentinelPrefix, StringComparison.Ordinal));
                Assert.Equal(generated.Sentinels.Count, generated.Sentinels.Distinct(StringComparer.Ordinal).Count());
                string retained = string.Join('\u001F', result.Value.Records.SelectMany(record => record.Values));
                foreach (string sentinel in generated.Sentinels)
                {
                    Assert.Contains(sentinel, generated.Text, StringComparison.Ordinal);
                    Assert.DoesNotContain(sentinel, retained, StringComparison.Ordinal);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void ShopifyFile_AnyGeneratedCase_MapsToOneProductPerHandleAndOneVariantPerRecord()
    {
        ShopifyFileGenerators.File().Sample(
            generated =>
            {
                ImportCandidates candidates = Map(generated.Text);

                Assert.Equal(generated.Products.Count, candidates.Products.Count);
                foreach (ProductDefinition product in generated.Products)
                {
                    ProductCandidate candidate = Assert.Single(candidates.Products, candidate => candidate.Handle == product.Handle);
                    Assert.Equal(product.Title, candidate.Title);
                    Assert.Equal(product.Type, candidate.ShopifyType);
                    Assert.Equal(product.Variants.Count, candidate.Variants.Count);
                    Assert.All(candidate.Variants, variant => Assert.False(variant.HasError));
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Catalog_AnyGeneratedScenario_IsConsistentAndCompatibleWithFromFacts()
    {
        CatalogGenerators.Scenario().Sample(
            scenario =>
            {
                ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(
                    ShopifyFileGenerators.Render(scenario.Products, includeSentinels: false).Text,
                    CsvLimits.Default,
                    ShopifyColumns.IsRetained);
                Assert.True(parsed.IsSuccess);
                ImportCandidates candidates = ImportCandidateMapper.Map(ShopifyRecordReader.Read(parsed.Value), parsed.Value, s_options, includeArchived: false);
                HashSet<string> fileKeys = candidates.Products
                    .Select(product => product.ExternalKey)
                    .Concat(candidates.Products.SelectMany(product => product.Variants).Select(variant => variant.ExternalKey))
                    .ToHashSet(StringComparer.Ordinal);
                ImportCatalogFacts facts = scenario.Facts;

                InMemoryImportCatalog catalog = InMemoryImportCatalog.FromFacts("Shopify", facts);

                Assert.Equal(facts.Products.Count, catalog.Products.Count);
                Assert.Equal(facts.Variants.Count, catalog.Variants.Count);
                Assert.Equal(facts.Mappings.Count, catalog.Mappings.Count);
                Assert.Equal(facts.ExternalRefs.Count, catalog.ExternalRefs.Count);
                Assert.Equal(facts.Products.Count, facts.Products.Select(product => product.ProductId).Distinct().Count());
                Assert.Equal(facts.Variants.Count, facts.Variants.Select(variant => variant.VariantId).Distinct().Count());
                Assert.Equal(facts.Variants.Count, facts.Variants.Select(variant => variant.Sku).Distinct(StringComparer.OrdinalIgnoreCase).Count());
                Assert.All(facts.Variants, variant => Assert.Contains(facts.Products, product => product.ProductId == variant.ProductId));
                Assert.All(facts.Mappings, mapping => Assert.Contains(mapping.ExternalId, fileKeys));
                Assert.All(facts.ExternalRefs, reference => Assert.Contains(reference.ExternalId, fileKeys));
                Assert.All(facts.Mappings, mapping => Assert.True(OwnerExists(facts, mapping.OwnerType, mapping.InternalId)));
                Assert.All(facts.ExternalRefs, reference => Assert.True(OwnerExists(facts, reference.OwnerType, reference.OwnerId)));
                Assert.Equal(facts.Mappings.Count, facts.Mappings.Select(mapping => mapping.ExternalId).Distinct(StringComparer.Ordinal).Count());
            },
            iter: Iterations);
    }

    [Fact]
    public void Catalog_GeneratedScenarios_CoverEveryMappingAndReferenceCombination()
    {
        // Sample runs on several threads, so the combinations are collected in a concurrent dictionary.
        var combinations = new ConcurrentDictionary<(bool Mapped, bool Referenced), bool>();

        CatalogGenerators.Scenario().Sample(
            scenario =>
            {
                foreach (ExistingVariantFact variant in scenario.Facts.Variants)
                {
                    combinations.TryAdd(
                        (scenario.Facts.Mappings.Any(mapping => mapping.InternalId == variant.VariantId),
                        scenario.Facts.ExternalRefs.Any(reference => reference.OwnerId == variant.VariantId)),
                        true);
                }
            },
            iter: CoverageIterations);

        Assert.Equal(4, combinations.Count);
    }

    [Fact]
    public void HtmlDocument_AnyGeneratedCase_ConvertsToTheModelText()
    {
        HtmlDocumentGenerators.Document().Sample(
            generated => Assert.Equal(generated.ExpectedText, HtmlToPlainText.Convert(generated.Source)),
            iter: Iterations);
    }

    private static ImportCandidates Map(string text)
    {
        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(text, CsvLimits.Default, ShopifyColumns.IsRetained);
        Assert.True(parsed.IsSuccess);
        return ImportCandidateMapper.Map(ShopifyRecordReader.Read(parsed.Value), parsed.Value, s_options, includeArchived: false);
    }

    private static bool OwnerExists(ImportCatalogFacts facts, string ownerType, Guid ownerId)
    {
        return ownerType == InMemoryImportCatalog.ProductOwnerType
            ? facts.Products.Any(product => product.ProductId == ownerId)
            : facts.Variants.Any(variant => variant.VariantId == ownerId);
    }
}
