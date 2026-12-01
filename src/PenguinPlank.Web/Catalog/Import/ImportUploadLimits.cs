using System.Globalization;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>
/// The upload limits shown to the Owner and enforced in the browser before any request is sent
/// (requirements 17.2, 17.3). The server stays authoritative.
/// </summary>
/// <remarks>
/// The web project does not reference the domain, so these values repeat the server defaults in
/// <c>CsvLimits</c>. Keep them in step with that type.
/// </remarks>
public static class ImportUploadLimits
{
    /// <summary>The largest file the page will send, in bytes (10 MiB).</summary>
    public const long MaxFileBytes = 10_485_760;

    /// <summary>The largest number of data records the server accepts.</summary>
    public const int MaxRecords = 10_000;

    /// <summary>The largest number of columns the server accepts.</summary>
    public const int MaxColumns = 250;

    /// <summary>The only file encoding the server accepts.</summary>
    public const string Encoding = "UTF-8";

    /// <summary>Gets the sentence that states every limit before upload.</summary>
    public static string LimitsStatement { get; } = string.Create(
        CultureInfo.InvariantCulture,
        $"Limits: file size up to {MaxFileBytes:N0} bytes (10 MiB), up to {MaxRecords:N0} records, up to {MaxColumns:N0} columns. The file must be encoded as {Encoding}.");

    /// <summary>Checks whether a file is larger than the limit.</summary>
    /// <param name="sizeBytes">The file size in bytes.</param>
    /// <returns><see langword="true"/> when the file must not be sent.</returns>
    public static bool IsTooLarge(long sizeBytes) => sizeBytes > MaxFileBytes;

    /// <summary>Builds the message shown when a file is larger than the limit.</summary>
    /// <param name="sizeBytes">The file size in bytes.</param>
    /// <returns>A message that states the file size and the limit.</returns>
    public static string DescribeTooLarge(long sizeBytes) => string.Create(
        CultureInfo.InvariantCulture,
        $"The file is {sizeBytes:N0} bytes. The limit is {MaxFileBytes:N0} bytes (10 MiB). Nothing was sent. Choose a smaller file.");
}
