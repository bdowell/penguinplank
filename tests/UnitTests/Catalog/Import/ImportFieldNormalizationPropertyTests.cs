using System.Globalization;
using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 9 (requirements 3.13, 3.14, 4.1, 4.5, 4.6, 4.7, 4.10), <em>Field normalization</em>. Text trimming, the
/// leading apostrophe rule, price parsing, length limits, and the SKU-in-barcode hint are checked against values
/// generated around each rule. No storage or application startup is needed.
/// </summary>
public sealed class ImportFieldNormalizationPropertyTests
{
    private const int Iterations = 300;

    private const string Header = "Handle,Title,Body (HTML),Type,Status,Option1 Name,Option1 Value,Variant SKU,Variant Barcodes,Variant Price\r\n";

    private const string Alphanumerics = "0123456789abcdefghijklmnopqrstuvwxyz";

    private static readonly ImportOptions s_options = new("Shopify", "test-shop", "each");

    private static readonly string[] s_padding = ["", " ", "  ", "\t", " \t "];

    private static readonly Gen<string> s_genPadding = Gen.Int[0, s_padding.Length - 1].Select(index => s_padding[index]);

    private static readonly Gen<string> s_genAlphanumeric =
        Gen.Int[0, Alphanumerics.Length - 1].Array[1, 20].Select(indexes => new string(indexes.Select(index => Alphanumerics[index]).ToArray()));

    // Price parts: whole units, number of decimal places, and the fraction value.
    private static readonly Gen<(long Whole, int Places, int Fraction)> s_genPrice =
        Gen.Select(Gen.Long[0, 999_999], Gen.Int[0, 4], Gen.Int[0, 9999], (whole, places, fraction) =>
            (whole, places, places == 0 ? 0 : fraction % (int)Math.Pow(10, places)));

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void Map_AnyTypeText_IsAbsentExactlyWhenBlankOtherwiseTrimmed()
    {
        Gen.Select(s_genPadding, s_genPadding, s_genAlphanumeric, Gen.Bool).Sample(
            parts =>
            {
                (string left, string right, string core, bool isBlank) = parts;
                string raw = isBlank ? left + right : left + core + right;

                ImportCandidates candidates = Map(type: raw, sku: "sku-1");

                string? expected = isBlank ? null : core;
                Assert.Equal(expected, candidates.Products[0].ShopifyType);
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void CleanCode_AnyValue_RemovesExactlyOneLeadingApostropheAndKeepsLeadingZeros()
    {
        Gen.Select(s_genPadding, s_genPadding, Gen.Int[0, 2], Gen.Int[0, 4], s_genAlphanumeric).Sample(
            parts =>
            {
                (string left, string right, int apostrophes, int zeros, string body) = parts;
                string core = new string('0', zeros) + body;
                string raw = left + new string('\'', apostrophes) + core + right;

                string? cleaned = ImportCandidateMapper.CleanCode(raw);

                string expected = apostrophes == 0 ? core : new string('\'', apostrophes - 1) + core;
                Assert.Equal(expected, cleaned);
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void CleanCode_BlankOrApostropheOnly_IsAbsent()
    {
        Gen.Select(s_genPadding, s_genPadding, Gen.Bool).Sample(
            parts =>
            {
                (string left, string right, bool hasApostrophe) = parts;

                string? cleaned = ImportCandidateMapper.CleanCode(left + (hasApostrophe ? "'" : string.Empty) + right);

                Assert.Null(cleaned);
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void TryParsePrice_AnyNonNegativeDecimalWithAtMostFourPlaces_AcceptsAndKeepsTheWrittenValue()
    {
        s_genPrice.Sample(
            price =>
            {
                string text = WritePrice(price);

                bool accepted = ImportCandidateMapper.TryParsePrice(text, out decimal value);

                Assert.True(accepted, text);
                Assert.Equal(ExpectedPrice(price), value);
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void TryParsePrice_AnyValueBreakingARule_Rejects()
    {
        Gen.Select(s_genPrice, Gen.Int[0, 8]).Sample(
            parts =>
            {
                (long Whole, int Places, int Fraction) price = parts.Item1;
                string valid = WritePrice(price);
                string text = parts.Item2 switch
                {
                    0 => "-" + valid,
                    1 => "$" + valid,
                    2 => "\u20AC" + valid,
                    3 => (price.Whole + 1000).ToString("N0", CultureInfo.InvariantCulture) + ".00",
                    4 => price.Whole.ToString(CultureInfo.InvariantCulture) + ".12345",
                    5 => "." + (price.Fraction + 1).ToString(CultureInfo.InvariantCulture),
                    6 => valid + "x",
                    7 => valid + ",5",
                    _ => valid + " USD",
                };

                bool accepted = ImportCandidateMapper.TryParsePrice(text, out _);

                Assert.False(accepted, text);
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void Map_AnyPrice_StoresAcceptedValueExactlyAndReportsOnlyInvalidOnes()
    {
        Gen.Select(s_genPrice, Gen.Int[0, 3]).Sample(
            parts =>
            {
                string valid = WritePrice(parts.Item1);
                string written = parts.Item2 switch
                {
                    0 => valid,
                    1 => "$" + valid,
                    2 => "-" + valid,
                    _ => valid + ".99999",
                };

                ImportCandidates candidates = Map(price: written, sku: "sku-1");

                VariantCandidate variant = Assert.Single(candidates.Products[0].Variants);
                bool hasPriceError = variant.Messages.Any(message => message.Code == ImportMessageCodes.PriceInvalid);
                if (parts.Item2 == 0)
                {
                    Assert.False(hasPriceError);
                    Assert.Equal(ExpectedPrice(parts.Item1), variant.RetailPrice);
                }
                else
                {
                    Assert.True(hasPriceError);
                    Assert.Null(variant.RetailPrice);
                }
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void Map_TitleAroundLimit_IsErrorExactlyWhenOverTwoHundredCharacters()
    {
        Gen.Int[195, 205].Sample(
            length =>
            {
                ImportCandidates candidates = Map(title: new string('t', length), sku: "sku-1");

                Assert.Equal(length > 200, HasTooLong(candidates, ShopifyColumns.Title));
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void Map_TypeAroundLimit_IsErrorExactlyWhenOverTwoHundredCharacters()
    {
        Gen.Int[195, 205].Sample(
            length =>
            {
                ImportCandidates candidates = Map(type: new string('y', length), sku: "sku-1");

                Assert.Equal(length > 200, HasTooLong(candidates, "Type"));
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void Map_SkuAroundLimit_IsErrorExactlyWhenOverSixtyFourCharacters()
    {
        Gen.Int[60, 70].Sample(
            length =>
            {
                ImportCandidates candidates = Map(sku: new string('s', length));

                Assert.Equal(length > 64, HasTooLong(candidates, ShopifyColumns.VariantSku));
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void Map_BarcodeAroundLimit_IsErrorExactlyWhenOverSixtyFourCharacters()
    {
        Gen.Int[60, 70].Sample(
            length =>
            {
                ImportCandidates candidates = Map(sku: "sku-1", barcode: new string('9', length));

                Assert.Equal(length > 64, HasTooLong(candidates, "Variant Barcodes"));
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void Map_BlankSkuWithLetterBarcode_GetsHintWithoutRepeatingTheCellValue()
    {
        Gen.Select(Gen.Int[0, 9].Array[3, 10], Gen.Bool).Sample(
            parts =>
            {
                // "zq7" does not occur in any message text, so its presence would mean the cell was repeated.
                string barcode = "zq7" + string.Concat(parts.Item1.Select(digit => digit.ToString(CultureInfo.InvariantCulture)));
                string raw = parts.Item2 ? "'" + barcode : barcode;

                ImportCandidates candidates = Map(sku: string.Empty, barcode: raw);

                RecordDisposition record = Assert.Single(candidates.Records);
                Assert.Contains(record.Messages, message => message.Code == ImportMessageCodes.SkuRequired);
                ImportMessage hint = Assert.Single(record.Messages, message => message.Code == ImportMessageCodes.SkuRequiredHint);
                Assert.DoesNotContain(barcode, hint.Description, StringComparison.Ordinal);
                Assert.All(record.Messages, message => Assert.DoesNotContain(barcode, message.Description, StringComparison.Ordinal));
            },
            iter: Iterations);
    }

    // Feature: catalog-csv-import, Property 9: Field normalization
    [Fact]
    public void Map_BlankSkuWithBarcodeWithoutLetter_GetsNoHint()
    {
        Gen.Int[0, 9].Array[1, 12].Sample(
            digits =>
            {
                string barcode = string.Concat(digits.Select(digit => digit.ToString(CultureInfo.InvariantCulture)));

                ImportCandidates candidates = Map(sku: string.Empty, barcode: barcode);

                RecordDisposition record = Assert.Single(candidates.Records);
                Assert.Contains(record.Messages, message => message.Code == ImportMessageCodes.SkuRequired);
                Assert.DoesNotContain(record.Messages, message => message.Code == ImportMessageCodes.SkuRequiredHint);
            },
            iter: Iterations);
    }

    private static bool HasTooLong(ImportCandidates candidates, string column)
    {
        return candidates.Records
            .SelectMany(record => record.Messages)
            .Any(message => message.Code == ImportMessageCodes.ValueTooLong
                && string.Equals(message.Column, column, StringComparison.Ordinal));
    }

    private static string WritePrice((long Whole, int Places, int Fraction) price)
    {
        string whole = price.Whole.ToString(CultureInfo.InvariantCulture);
        return price.Places == 0
            ? whole
            : whole + "." + price.Fraction.ToString(CultureInfo.InvariantCulture).PadLeft(price.Places, '0');
    }

    private static decimal ExpectedPrice((long Whole, int Places, int Fraction) price)
    {
        return price.Whole + (price.Places == 0 ? 0m : price.Fraction / (decimal)Math.Pow(10, price.Places));
    }

    private static ImportCandidates Map(
        string title = "Title",
        string type = "Boards",
        string sku = "sku-1",
        string barcode = "",
        string price = "")
    {
        string record = string.Join(
            ',',
            "handle-1",
            Quote(title),
            string.Empty,
            Quote(type),
            "active",
            "Wood",
            "Maple",
            Quote(sku),
            Quote(barcode),
            Quote(price));

        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(Header + record + "\r\n", CsvLimits.Default, ShopifyColumns.IsRetained);
        Assert.True(parsed.IsSuccess, parsed.IsSuccess ? null : parsed.Error.Message);
        return ImportCandidateMapper.Map(ShopifyRecordReader.Read(parsed.Value), parsed.Value, s_options, includeArchived: true);
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
