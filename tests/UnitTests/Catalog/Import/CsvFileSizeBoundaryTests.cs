using System.Text;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Boundary examples for the 10,485,760-byte file size limit (Requirement 1.1). The upload reader
/// enforces the size and answers 413; these tests pin the limit value and show that a file of
/// exactly the limit, which satisfies every other limit, decodes and parses completely.
/// </summary>
public sealed class CsvFileSizeBoundaryTests
{
    private const int LimitBytes = 10_485_760;

    private const string Header = "Handle,Title,Variant SKU\n";

    private const int PaddedRecordCount = 200;

    [Fact]
    public void DefaultLimits_MaxFileBytes_IsTenMebibytes()
    {
        Assert.Equal(LimitBytes, CsvLimits.Default.MaxFileBytes);
    }

    [Fact]
    public void DecodeThenParse_FileOfExactlyTheLimit_ReturnsEveryRecord()
    {
        byte[] bytes = BuildFile(LimitBytes);

        ImportFileResult<string> decoded = CsvDecoder.Decode(bytes);
        Assert.True(decoded.IsSuccess);
        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(decoded.Value, CsvLimits.Default, retain: null);

        Assert.Equal(LimitBytes, bytes.Length);
        Assert.True(bytes.Length <= CsvLimits.Default.MaxFileBytes);
        Assert.True(parsed.IsSuccess);
        Assert.Equal(PaddedRecordCount, parsed.Value.Records.Count);
    }

    [Fact]
    public void BuildFile_OneByteOverTheLimit_ExceedsMaxFileBytes()
    {
        byte[] bytes = BuildFile(LimitBytes + 1);

        Assert.Equal(LimitBytes + 1, bytes.Length);
        Assert.True(bytes.Length > CsvLimits.Default.MaxFileBytes);
    }

    // ASCII only, so one character is one byte. Every field stays under the field length limit.
    private static byte[] BuildFile(int totalBytes)
    {
        int paddingBytes = totalBytes - Header.Length - (PaddedRecordCount * "h,,s\n".Length);
        int perRecord = paddingBytes / PaddedRecordCount;
        int remainder = paddingBytes % PaddedRecordCount;

        var builder = new StringBuilder(totalBytes);
        builder.Append(Header);
        for (int index = 0; index < PaddedRecordCount; index++)
        {
            int length = perRecord + (index < remainder ? 1 : 0);
            builder.Append("h,").Append('x', length).Append(",s\n");
        }

        return Encoding.ASCII.GetBytes(builder.ToString());
    }
}
