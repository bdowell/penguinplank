using System.Text;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Turns uploaded bytes into text. The only accepted encoding is UTF-8; a leading UTF-8 byte order
/// mark is removed, and no replacement character is ever substituted for bad bytes.
/// </summary>
public static class CsvDecoder
{
    /// <summary>The name of the supported encoding, used in error messages.</summary>
    public const string SupportedEncodingName = "UTF-8";

    private static readonly UTF8Encoding s_strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Decodes <paramref name="bytes"/> as UTF-8, rejecting any other encoding.</summary>
    /// <param name="bytes">The uploaded file content.</param>
    /// <returns>The text without a UTF-8 byte order mark, or an <see cref="ImportFileErrorCode.Encoding"/> error.</returns>
    public static ImportFileResult<string> Decode(ReadOnlySpan<byte> bytes)
    {
        string? otherEncoding = DetectUnsupportedBom(bytes);
        if (otherEncoding is not null)
        {
            return EncodingFailure($"The file starts with a {otherEncoding} byte order mark.");
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            bytes = bytes[3..];
        }

        try
        {
            return ImportFileResult.Success(s_strictUtf8.GetString(bytes));
        }
        catch (DecoderFallbackException)
        {
            return EncodingFailure("The file contains bytes that are not valid UTF-8.");
        }
    }

    private static string? DetectUnsupportedBom(ReadOnlySpan<byte> bytes)
    {
        // UTF-32 LE (FF FE 00 00) must be tested before UTF-16 LE (FF FE).
        if (bytes.StartsWith(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }))
        {
            return "UTF-32";
        }

        if (bytes.StartsWith(new byte[] { 0x00, 0x00, 0xFE, 0xFF }))
        {
            return "UTF-32";
        }

        if (bytes.StartsWith(new byte[] { 0xFF, 0xFE }) || bytes.StartsWith(new byte[] { 0xFE, 0xFF }))
        {
            return "UTF-16";
        }

        return null;
    }

    private static ImportFileResult<string> EncodingFailure(string detail)
    {
        return ImportFileResult.Failure<string>(new ImportFileError(
            ImportFileErrorCode.Encoding,
            $"{detail} The file must be encoded as {SupportedEncodingName}."));
    }
}
