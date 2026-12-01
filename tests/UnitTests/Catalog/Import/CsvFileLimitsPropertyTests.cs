using System.Text;
using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 3 (requirements 1.2, 1.3, 1.4, 1.6, 1.7): <em>File-level limits and decoding.</em> The
/// decoder and parser either return the input text and records (with a leading UTF-8 byte order
/// mark removed) or reject the whole file with an error that names the violated limit and the
/// value found, with no partial records. Invalid UTF-8 and UTF-16 or UTF-32 byte order marks are
/// rejected, and a replacement character is never substituted. Limits are small
/// <see cref="CsvLimits"/> values so generated inputs stay small; the file size limit is enforced by
/// the upload reader, not by these pure functions.
/// </summary>
public sealed class CsvFileLimitsPropertyTests
{
    private const int Iterations = 300;

    private const string TextAlphabet = "aZ1 ,\"\r\n\t=\u00E9\u2615\u4E2D";

    private const char ReplacementCharacter = '\uFFFD';

    private const string FillCell = "x";

    // At least the longest required header name ("Variant SKU"), so only a data field can exceed it.
    private const int MinimumFieldLimit = 11;

    private static readonly byte[] s_utf8Bom = [0xEF, 0xBB, 0xBF];

    private static readonly byte[][] s_unsupportedBoms =
    [
        [0xFF, 0xFE],
        [0xFE, 0xFF],
        [0xFF, 0xFE, 0x00, 0x00],
        [0x00, 0x00, 0xFE, 0xFF],
    ];

    // Bytes that can never occur in well-formed UTF-8, or that are a lead byte followed by ASCII.
    private static readonly byte[] s_invalidUtf8Bytes = [0x80, 0xBF, 0xC0, 0xC1, 0xC3, 0xE2, 0xF5, 0xFF];

    private static readonly string[] s_requiredHeader = [.. ShopifyColumns.RequiredColumns];

    private static readonly Gen<string> s_genText = Gen.String[Gen.Char[TextAlphabet], 0, 12];

    private static readonly Gen<string> s_genAsciiPrefix = Gen.String[Gen.Char["abcXYZ019 ,"], 0, 6];

    [Fact]
    public void Decode_ValidUtf8WithOrWithoutBom_ReturnsTheTextWithoutBom()
    {
        Gen.Select(s_genText, Gen.Bool).Sample(
            input =>
            {
                (string text, bool hasBom) = input;
                byte[] body = Encoding.UTF8.GetBytes(text);
                byte[] bytes = hasBom ? [.. s_utf8Bom, .. body] : body;

                ImportFileResult<string> result = CsvDecoder.Decode(bytes);

                Assert.True(result.IsSuccess);
                Assert.Equal(text, result.Value);
                Assert.DoesNotContain(ReplacementCharacter, result.Value);
            },
            iter: Iterations);
    }

    [Fact]
    public void Decode_InvalidUtf8Byte_RejectsWithEncodingErrorAndNoReplacement()
    {
        Gen.Select(s_genAsciiPrefix, Gen.Int[0, s_invalidUtf8Bytes.Length - 1], s_genAsciiPrefix, Gen.Bool).Sample(
            input =>
            {
                (string prefix, int invalidIndex, string suffix, bool hasBom) = input;
                byte[] bytes =
                [
                    .. hasBom ? s_utf8Bom : [],
                    .. Encoding.ASCII.GetBytes(prefix),
                    s_invalidUtf8Bytes[invalidIndex],
                    .. Encoding.ASCII.GetBytes(suffix),
                ];

                ImportFileResult<string> result = CsvDecoder.Decode(bytes);

                Assert.False(result.IsSuccess);
                Assert.Equal(ImportFileErrorCode.Encoding, result.Error.Code);
                Assert.Contains(CsvDecoder.SupportedEncodingName, result.Error.Message, StringComparison.Ordinal);
            },
            iter: Iterations);
    }

    [Fact]
    public void Decode_Utf16OrUtf32ByteOrderMark_RejectsWithEncodingError()
    {
        Gen.Select(Gen.Int[0, s_unsupportedBoms.Length - 1], Gen.Byte.Array[0, 6]).Sample(
            input =>
            {
                (int bomIndex, byte[] rest) = input;
                byte[] bytes = [.. s_unsupportedBoms[bomIndex], .. rest];

                ImportFileResult<string> result = CsvDecoder.Decode(bytes);

                Assert.False(result.IsSuccess);
                Assert.Equal(ImportFileErrorCode.Encoding, result.Error.Code);
            },
            iter: Iterations);
    }

    [Fact]
    public void DecodeThenParse_Utf8BomBeforeHeader_FirstColumnIsHandle()
    {
        Gen.Select(Gen.Bool, Gen.Int[1, 4]).Sample(
            input =>
            {
                (bool hasBom, int recordCount) = input;
                string text = BuildCsv(s_requiredHeader, recordCount, badRecordIndex: -1, badFieldIndex: 0, badLength: 1);
                byte[] body = Encoding.UTF8.GetBytes(text);
                byte[] bytes = hasBom ? [.. s_utf8Bom, .. body] : body;

                ImportFileResult<string> decoded = CsvDecoder.Decode(bytes);
                Assert.True(decoded.IsSuccess);
                ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(decoded.Value, CsvLimits.Default, retain: null);

                Assert.True(parsed.IsSuccess);
                Assert.Equal(ShopifyColumns.Handle, parsed.Value.Header.Columns[0]);
                Assert.Equal(recordCount, parsed.Value.Records.Count);
            },
            iter: Iterations);
    }

    [Fact]
    public void Parse_RecordCount_AcceptsUpToTheLimitAndRejectsMoreWithLimitAndCount()
    {
        Gen.Select(Gen.Int[1, 5], Gen.Int[1, 8]).Sample(
            input =>
            {
                (int maxRecords, int recordCount) = input;
                CsvLimits limits = CsvLimits.Default with { MaxRecords = maxRecords };
                string text = BuildCsv(s_requiredHeader, recordCount, badRecordIndex: -1, badFieldIndex: 0, badLength: 1);

                ImportFileResult<CsvParseResult> result = CsvParser.Parse(text, limits, retain: null);

                if (recordCount <= maxRecords)
                {
                    Assert.True(result.IsSuccess);
                    Assert.Equal(recordCount, result.Value.Records.Count);
                }
                else
                {
                    Assert.False(result.IsSuccess);
                    Assert.Equal(ImportFileErrorCode.TooManyRecords, result.Error.Code);
                    Assert.Equal(maxRecords, result.Error.Limit);
                    Assert.Equal(maxRecords + 1, result.Error.Found);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Parse_ColumnCount_AcceptsUpToTheLimitAndRejectsMoreWithLimitAndCount()
    {
        int requiredCount = s_requiredHeader.Length;
        Gen.Select(Gen.Int[requiredCount, requiredCount + 4], Gen.Int[requiredCount, requiredCount + 4]).Sample(
            input =>
            {
                (int maxColumns, int columnCount) = input;
                CsvLimits limits = CsvLimits.Default with { MaxColumns = maxColumns };
                string[] header = BuildHeader(columnCount);
                string text = BuildCsv(header, recordCount: 1, badRecordIndex: -1, badFieldIndex: 0, badLength: 1);

                ImportFileResult<CsvParseResult> result = CsvParser.Parse(text, limits, retain: null);

                if (columnCount <= maxColumns)
                {
                    Assert.True(result.IsSuccess);
                    Assert.Equal(columnCount, result.Value.Header.Columns.Count);
                }
                else
                {
                    Assert.False(result.IsSuccess);
                    Assert.Equal(ImportFileErrorCode.TooManyColumns, result.Error.Code);
                    Assert.Equal(maxColumns, result.Error.Limit);
                    Assert.Equal(columnCount, result.Error.Found);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Parse_FieldLength_AcceptsUpToTheLimitAndRejectsTheFirstOversizedFieldWithPosition()
    {
        Gen.Select(
            Gen.Int[MinimumFieldLimit, MinimumFieldLimit + 5],
            Gen.Int[1, 4],
            Gen.Int[0, 100],
            Gen.Int[0, s_requiredHeader.Length - 1],
            Gen.Int[0, 100]).Sample(
            input =>
            {
                (int maxFieldLength, int recordCount, int recordSeed, int fieldIndex, int lengthSeed) = input;
                int recordIndex = recordSeed % recordCount;
                int fieldLength = 1 + (lengthSeed % (maxFieldLength + 4));
                CsvLimits limits = CsvLimits.Default with { MaxFieldLength = maxFieldLength };
                string text = BuildCsv(s_requiredHeader, recordCount, recordIndex, fieldIndex, fieldLength);

                ImportFileResult<CsvParseResult> result = CsvParser.Parse(text, limits, retain: null);

                if (fieldLength <= maxFieldLength)
                {
                    Assert.True(result.IsSuccess);
                    Assert.Equal(recordCount, result.Value.Records.Count);
                    Assert.Equal(new string('x', fieldLength), result.Value.Records[recordIndex].Values[fieldIndex]);
                }
                else
                {
                    Assert.False(result.IsSuccess);
                    Assert.Equal(ImportFileErrorCode.FieldTooLong, result.Error.Code);
                    Assert.Equal(maxFieldLength, result.Error.Limit);
                    Assert.Equal(recordIndex + 1, result.Error.RecordNumber);
                    Assert.Equal(recordIndex + 2, result.Error.LineNumber);
                    Assert.Equal(s_requiredHeader[fieldIndex], result.Error.Column);
                }
            },
            iter: Iterations);
    }

    private static string[] BuildHeader(int columnCount)
    {
        var header = new List<string>(s_requiredHeader);
        for (int index = s_requiredHeader.Length; index < columnCount; index++)
        {
            header.Add($"c{index}");
        }

        return [.. header];
    }

    /// <summary>
    /// Builds CSV text whose every data field is <see cref="FillCell"/>, except that field
    /// <paramref name="badFieldIndex"/> of record <paramref name="badRecordIndex"/> (zero-based, or
    /// negative for none) has <paramref name="badLength"/> characters.
    /// </summary>
    private static string BuildCsv(string[] header, int recordCount, int badRecordIndex, int badFieldIndex, int badLength)
    {
        var records = new List<IReadOnlyList<string>>();
        for (int record = 0; record < recordCount; record++)
        {
            string[] values = new string[header.Length];
            for (int field = 0; field < values.Length; field++)
            {
                values[field] = record == badRecordIndex && field == badFieldIndex
                    ? new string('x', badLength)
                    : FillCell;
            }

            records.Add(values);
        }

        return CsvWriter.Format(new CsvTable(header, records), neutralizeFormulas: false);
    }
}
