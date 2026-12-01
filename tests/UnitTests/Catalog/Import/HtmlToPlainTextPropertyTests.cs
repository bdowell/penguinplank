using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 10 (requirements 4.2, 4.3, 4.8), <em>HTML to plain text</em>. Documents of paragraphs, headings, line
/// breaks, lists, entities, attributes, script, style, and comments are generated together with a model renderer, and
/// the converter must equal the model. The 4,000-character description limit is checked through the mapper on the
/// same input and on text sized around the limit.
/// </summary>
public sealed class HtmlToPlainTextPropertyTests
{
    private const int Iterations = 300;

    private const int MaxDescriptionLength = 4000;

    private const string Header = "Handle,Title,Body (HTML),Type,Status,Option1 Name,Option1 Value,Variant SKU,Variant Barcodes,Variant Price\r\n";

    private static readonly ImportOptions s_options = new("Shopify", "test-shop", "each");

    // Feature: catalog-csv-import, Property 10: HTML to plain text
    [Fact]
    public void Convert_AnyGeneratedDocument_EqualsModelRenderedTextAndMapperAppliesTheLengthLimit()
    {
        Gen.Select(HtmlTreeGenerator.Document(), Gen.Int[MaxDescriptionLength - 10, MaxDescriptionLength + 10], Gen.Bool).Sample(
            parts =>
            {
                (HtmlFragment document, int boundaryLength, bool useBoundary) = parts;
                string expectedText = HtmlModelRenderer.Render(document.Tokens);

                string actualText = HtmlToPlainText.Convert(document.Source);

                Assert.Equal(expectedText, actualText);
                Assert.DoesNotContain(HtmlTreeGenerator.DiscardedMarker, actualText, StringComparison.Ordinal);

                string body = useBoundary ? "<p>" + new string('a', boundaryLength) + "</p>" : document.Source;
                string expectedDescription = useBoundary ? new string('a', boundaryLength) : expectedText;
                AssertDescriptionRule(body, expectedDescription);
            },
            iter: Iterations);
    }

    private static void AssertDescriptionRule(string body, string expectedDescription)
    {
        ImportCandidates candidates = Map(body);

        ProductCandidate product = Assert.Single(candidates.Products);
        bool hasLimitError = candidates.Records
            .All(record => record.Messages.Any(message => message.Code == ImportMessageCodes.DescriptionTooLong));
        bool hasNoLimitError = candidates.Records
            .All(record => record.Messages.All(message => message.Code != ImportMessageCodes.DescriptionTooLong));

        if (expectedDescription.Length > MaxDescriptionLength)
        {
            Assert.True(hasLimitError, "Every record of the Handle must carry DESCRIPTION_TOO_LONG.");
            Assert.Null(product.Description);
        }
        else
        {
            Assert.True(hasNoLimitError, "No record may carry DESCRIPTION_TOO_LONG.");
            Assert.Equal(expectedDescription.Length == 0 ? null : expectedDescription, product.Description);
        }
    }

    private static ImportCandidates Map(string bodyHtml)
    {
        string first = string.Join(
            ',',
            "handle-1",
            Quote("Title"),
            Quote(bodyHtml),
            Quote("Boards"),
            "active",
            "Wood",
            "Maple",
            Quote("sku-1"),
            Quote(string.Empty),
            Quote(string.Empty));
        string second = "handle-1,,,,,,Walnut,sku-2,,";

        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(
            Header + first + "\r\n" + second + "\r\n",
            CsvLimits.Default,
            ShopifyColumns.IsRetained);
        Assert.True(parsed.IsSuccess, parsed.IsSuccess ? null : parsed.Error.Message);
        return ImportCandidateMapper.Map(ShopifyRecordReader.Read(parsed.Value), parsed.Value, s_options, includeArchived: true);
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
