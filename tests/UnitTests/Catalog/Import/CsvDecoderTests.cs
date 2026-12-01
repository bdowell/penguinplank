using System.Text;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class CsvDecoderTests
{
    [Fact]
    public void Decode_PlainUtf8_ReturnsText()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("Handle,Title\r\nmug,Café ☕\r\n");

        ImportFileResult<string> result = CsvDecoder.Decode(bytes);

        Assert.True(result.IsSuccess);
        Assert.Equal("Handle,Title\r\nmug,Café ☕\r\n", result.Value);
    }

    [Fact]
    public void Decode_Utf8Bom_RemovesBomOnly()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. "Handle"u8.ToArray()];

        ImportFileResult<string> result = CsvDecoder.Decode(bytes);

        Assert.True(result.IsSuccess);
        Assert.Equal("Handle", result.Value);
    }

    [Fact]
    public void Decode_EmptyBytes_ReturnsEmptyText()
    {
        ImportFileResult<string> result = CsvDecoder.Decode([]);

        Assert.True(result.IsSuccess);
        Assert.Equal(string.Empty, result.Value);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x48, 0x00 }, "UTF-16")]
    [InlineData(new byte[] { 0xFE, 0xFF, 0x00, 0x48 }, "UTF-16")]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x00, 0x00, 0x48, 0x00, 0x00, 0x00 }, "UTF-32")]
    [InlineData(new byte[] { 0x00, 0x00, 0xFE, 0xFF, 0x00, 0x00, 0x00, 0x48 }, "UTF-32")]
    public void Decode_UtfSixteenOrThirtyTwoBom_RejectsNamingSupportedEncoding(byte[] bytes, string detected)
    {
        ImportFileResult<string> result = CsvDecoder.Decode(bytes);

        Assert.False(result.IsSuccess);
        Assert.Equal(ImportFileErrorCode.Encoding, result.Error.Code);
        Assert.Contains(detected, result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("UTF-8", result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new byte[] { 0x48, 0xFF, 0x49 })]
    [InlineData(new byte[] { 0xC3 })]
    [InlineData(new byte[] { 0xC0, 0xAF })]
    [InlineData(new byte[] { 0xED, 0xA0, 0x80 })]
    public void Decode_InvalidUtf8_RejectsWithoutReplacementCharacter(byte[] bytes)
    {
        ImportFileResult<string> result = CsvDecoder.Decode(bytes);

        Assert.False(result.IsSuccess);
        Assert.Equal(ImportFileErrorCode.Encoding, result.Error.Code);
        Assert.Contains("UTF-8", result.Error.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void Default_Limits_MatchRequirement()
    {
        CsvLimits limits = CsvLimits.Default;

        Assert.Equal(10_485_760, limits.MaxFileBytes);
        Assert.Equal(10_000, limits.MaxRecords);
        Assert.Equal(250, limits.MaxColumns);
        Assert.Equal(65_536, limits.MaxFieldLength);
    }

    [Theory]
    [InlineData(0, 1, 1, 1)]
    [InlineData(1, -1, 1, 1)]
    [InlineData(1, 1, 0, 1)]
    [InlineData(1, 1, 1, 0)]
    public void CsvLimits_NonPositiveValue_Throws(int bytes, int records, int columns, int fieldLength)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CsvLimits(bytes, records, columns, fieldLength));
    }

    [Fact]
    public void Failure_CarriesLimitFoundAndPosition()
    {
        var error = new ImportFileError(ImportFileErrorCode.FieldTooLong, "too long", 65_536, 70_000, 3, 9, "Title");

        ImportFileResult<string> result = ImportFileResult.Failure<string>(error);

        Assert.False(result.IsSuccess);
        Assert.Equal(error, result.Error);
        Assert.Equal(65_536, result.Error.Limit);
        Assert.Equal(70_000, result.Error.Found);
        Assert.Equal(3, result.Error.RecordNumber);
        Assert.Equal(9, result.Error.LineNumber);
        Assert.Equal("Title", result.Error.Column);
    }
}
