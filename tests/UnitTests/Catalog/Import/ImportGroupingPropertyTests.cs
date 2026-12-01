using System.Globalization;
using System.Text;
using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 7 (requirements 3.1, 3.2, 3.3, 3.4, 3.7), <em>Grouping of the multi-row format</em>. Products are
/// rendered as Shopify records, the later records of each Handle are moved to arbitrary later positions, and the
/// mapper output is compared. No storage or application startup is needed.
/// </summary>
public sealed class ImportGroupingPropertyTests
{
    private const int Iterations = 300;

    private const int MaximumProducts = 4;

    private const int MaximumRecordsPerProduct = 5;

    private const string Header = "Handle,Title,Body (HTML),Type,Status,Option1 Name,Option1 Value,Variant SKU,Variant Price\r\n";

    private const string ProductType = "Boards";

    private const string OptionName = "Wood";

    private static readonly ImportOptions s_options = new("Shopify", "test-shop", "each");

    private static readonly Gen<List<int>> s_genProductCodes = Gen.Int[0, 1000].List[1, MaximumProducts];

    private static readonly Gen<List<int>> s_genShuffleKeys =
        Gen.Int[0, 1_000_000].List[MaximumProducts * MaximumRecordsPerProduct, MaximumProducts * MaximumRecordsPerProduct];

    [Fact]
    public void Map_LaterRecordsMovedToLaterPositions_ProductAndVariantSetsUnchanged()
    {
        Gen.Select(s_genProductCodes, s_genShuffleKeys).Sample(
            input =>
            {
                List<ProductSpec> products = BuildProducts(input.Item1);
                ImportCandidates canonical = Map(Render(products, CanonicalOrder(products)));
                ImportCandidates shuffled = Map(Render(products, ShuffledOrder(products, input.Item2)));

                Assert.Equal(products.Count, canonical.Products.Count);
                Assert.Equal(products.Count, shuffled.Products.Count);
                foreach (ProductCandidate expected in canonical.Products)
                {
                    ProductCandidate actual = Assert.Single(shuffled.Products, product => product.Handle == expected.Handle);
                    Assert.Equal(expected.ExternalKey, actual.ExternalKey);
                    Assert.Equal(expected.Title, actual.Title);
                    Assert.Equal(expected.ShopifyType, actual.ShopifyType);
                    Assert.Equal(expected.OptionNames, actual.OptionNames);
                    Assert.Equal(VariantSet(expected), VariantSet(actual));
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Map_AnyOrder_ProductValuesComeFromFirstRecordAndVariantCountEqualsRecordsWithSku()
    {
        Gen.Select(s_genProductCodes, s_genShuffleKeys).Sample(
            input =>
            {
                List<ProductSpec> products = BuildProducts(input.Item1);

                ImportCandidates candidates = Map(Render(products, ShuffledOrder(products, input.Item2)));

                foreach (ProductSpec spec in products)
                {
                    ProductCandidate candidate = Assert.Single(candidates.Products, product => product.Handle == spec.Handle);
                    Assert.Equal(spec.FirstTitle, candidate.Title);
                    Assert.Equal(ProductType, candidate.ShopifyType);
                    Assert.Equal(OptionName, candidate.OptionNames[0]);
                    Assert.Equal(spec.VariantCount, candidate.Variants.Count);
                }

                Assert.Equal(products.Sum(spec => spec.VariantCount), candidates.Products.Sum(product => product.Variants.Count));
            },
            iter: Iterations);
    }

    [Fact]
    public void Map_LaterRecordWithConflictingProductValue_WarnsAndKeepsFirstRecordValues()
    {
        Gen.Select(s_genProductCodes, s_genShuffleKeys).Sample(
            input =>
            {
                List<ProductSpec> products = BuildProducts(input.Item1);

                ImportCandidates candidates = Map(Render(products, ShuffledOrder(products, input.Item2)));

                foreach (ProductSpec spec in products.Where(spec => spec.ConflictsOnLaterRecords))
                {
                    ProductCandidate candidate = Assert.Single(candidates.Products, product => product.Handle == spec.Handle);
                    Assert.Equal(spec.FirstTitle, candidate.Title);
                    Assert.Equal(ProductType, candidate.ShopifyType);

                    RecordDisposition[] later = candidates.Records
                        .Where(record => IsHandle(record, spec.Handle) && record.RecordNumber != candidate.FirstRecordNumber)
                        .ToArray();
                    Assert.NotEmpty(later);
                    Assert.All(
                        later,
                        record =>
                        {
                            ImportMessage[] ignored = record.Messages
                                .Where(message => message.Code == ImportMessageCodes.ProductValueIgnored)
                                .ToArray();
                            Assert.NotEmpty(ignored);
                            Assert.All(ignored, message => Assert.Equal(ImportSeverity.Warning, message.Severity));
                        });
                }

                foreach (ProductSpec spec in products.Where(spec => !spec.ConflictsOnLaterRecords))
                {
                    Assert.DoesNotContain(
                        candidates.Records.Where(record => IsHandle(record, spec.Handle)).SelectMany(record => record.Messages),
                        message => message.Code == ImportMessageCodes.ProductValueIgnored);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Map_BlankTitleOnFirstRecord_MarksEveryRecordOfThatHandleAsError()
    {
        Gen.Select(s_genProductCodes, s_genShuffleKeys).Sample(
            input =>
            {
                List<ProductSpec> products = BuildProducts(input.Item1);

                ImportCandidates candidates = Map(Render(products, ShuffledOrder(products, input.Item2)));

                foreach (ProductSpec spec in products)
                {
                    RecordDisposition[] records = candidates.Records.Where(record => IsHandle(record, spec.Handle)).ToArray();
                    Assert.Equal(spec.RecordCount, records.Length);
                    Assert.All(
                        records,
                        record => Assert.Equal(
                            spec.HasBlankFirstTitle,
                            record.Messages.Any(message =>
                                message.Code == ImportMessageCodes.TitleRequired && message.Severity == ImportSeverity.Error)));

                    ProductCandidate candidate = Assert.Single(candidates.Products, product => product.Handle == spec.Handle);
                    Assert.All(
                        candidate.Variants,
                        variant => Assert.Equal(spec.HasBlankFirstTitle, variant.HasError));
                }
            },
            iter: Iterations);
    }

    private static ImportCandidates Map(string text)
    {
        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(text, CsvLimits.Default, ShopifyColumns.IsRetained);
        Assert.True(parsed.IsSuccess, parsed.IsSuccess ? null : parsed.Error.Message);
        return ImportCandidateMapper.Map(ShopifyRecordReader.Read(parsed.Value), parsed.Value, s_options, includeArchived: false);
    }

    private static bool IsHandle(RecordDisposition record, string handle)
    {
        return string.Equals(record.Handle, handle, StringComparison.OrdinalIgnoreCase);
    }

    private static string[] VariantSet(ProductCandidate product)
    {
        return product.Variants
            .Select(variant => string.Join('\u001F', variant.Sku, variant.VariantName, variant.ExternalKey, variant.HasError))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Decodes each code into a product definition. The code selects the variant count, the number of records without a
    /// SKU, whether the first Title is blank, and whether the later records carry conflicting product values.
    /// </summary>
    private static List<ProductSpec> BuildProducts(List<int> codes)
    {
        var products = new List<ProductSpec>(codes.Count);
        for (int index = 0; index < codes.Count; index++)
        {
            int code = codes[index];
            int variantCount = 1 + (code % 4);
            int blankSkuCount = (code / 4) % 2;
            bool blankTitle = (code / 8) % 3 == 0;
            bool conflicts = (code / 24) % 2 == 0;
            products.Add(new ProductSpec(index, variantCount, blankSkuCount, blankTitle, conflicts));
        }

        return products;
    }

    private static List<(int Product, int Record)> CanonicalOrder(List<ProductSpec> products)
    {
        return products
            .SelectMany(spec => Enumerable.Range(0, spec.RecordCount).Select(record => (spec.Index, record)))
            .ToList();
    }

    /// <summary>
    /// Orders the records by the sort keys, then reassigns record positions so the first record of every Handle
    /// stays first and the later records keep their relative order at the moved positions.
    /// </summary>
    private static List<(int Product, int Record)> ShuffledOrder(List<ProductSpec> products, List<int> keys)
    {
        List<int> productSequence = products
            .SelectMany(spec => Enumerable.Repeat(spec.Index, spec.RecordCount))
            .Select((product, position) => (Product: product, Key: keys[position]))
            .OrderBy(entry => entry.Key)
            .Select(entry => entry.Product)
            .ToList();

        var nextRecord = new int[products.Count];
        var order = new List<(int Product, int Record)>(productSequence.Count);
        foreach (int product in productSequence)
        {
            order.Add((product, nextRecord[product]));
            nextRecord[product]++;
        }

        return order;
    }

    private static string Render(List<ProductSpec> products, List<(int Product, int Record)> order)
    {
        var builder = new StringBuilder(Header);
        foreach ((int product, int record) in order)
        {
            builder.Append(products[product].RenderRecord(record)).Append("\r\n");
        }

        return builder.ToString();
    }

    /// <summary>One product definition rendered as Shopify records. Record 0 is the first record of the Handle.</summary>
    private sealed class ProductSpec
    {
        public ProductSpec(int index, int variantCount, int blankSkuCount, bool blankTitle, bool conflicts)
        {
            Index = index;
            VariantCount = variantCount;
            BlankSkuCount = blankSkuCount;
            HasBlankFirstTitle = blankTitle;
            ConflictsOnLaterRecords = conflicts && RecordCount > 1;
        }

        public int Index { get; }

        public int VariantCount { get; }

        public int BlankSkuCount { get; }

        public bool HasBlankFirstTitle { get; }

        public bool ConflictsOnLaterRecords { get; }

        public int RecordCount => VariantCount + BlankSkuCount;

        public string Handle => string.Create(CultureInfo.InvariantCulture, $"handle-{Index}");

        public string? FirstTitle => HasBlankFirstTitle ? null : string.Create(CultureInfo.InvariantCulture, $"Title {Index}");

        public string RenderRecord(int record)
        {
            bool isFirst = record == 0;
            string sku = record < VariantCount
                ? string.Create(CultureInfo.InvariantCulture, $"SKU-{Index}-{record}")
                : string.Empty;
            string optionValue = string.Create(CultureInfo.InvariantCulture, $"Wood {record}");

            if (isFirst)
            {
                return string.Join(',', Handle, FirstTitle ?? string.Empty, string.Empty, ProductType, "active", OptionName, optionValue, sku, "10.00");
            }

            string title = ConflictsOnLaterRecords ? "Other Title" : string.Empty;
            string type = ConflictsOnLaterRecords ? "Other Type" : string.Empty;
            return string.Join(',', Handle.ToUpperInvariant(), title, string.Empty, type, string.Empty, string.Empty, optionValue, sku, string.Empty);
        }
    }
}
