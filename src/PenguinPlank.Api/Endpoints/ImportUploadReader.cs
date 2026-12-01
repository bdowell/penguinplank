using System.Security.Cryptography;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// The bytes of an accepted catalog import upload and their SHA-256 (requirements 1.1, 1.8).
/// </summary>
/// <param name="Content">The raw file bytes, never longer than the configured maximum.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 of <paramref name="Content"/>.</param>
public sealed record ImportUpload(ReadOnlyMemory<byte> Content, string Sha256);

/// <summary>
/// Reads the raw <c>text/csv</c> request body of a catalog import preview (design decision D2).
/// </summary>
/// <remarks>
/// The reader holds no business logic. It rejects an unsupported content type or a declared
/// <c>Content-Length</c> over the limit before reading any byte, then reads the body into memory
/// with a counting loop that stops at <c>maxFileBytes + 1</c> bytes, so an undeclared or understated
/// length cannot buffer more than one byte over the limit. The body is never written to disk. Every
/// rejection is an <see cref="ErrorCode.UploadRejected"/> failure (HTTP 413).
/// </remarks>
public static class ImportUploadReader
{
    private const int ReadBufferSize = 81_920;

    private static readonly string[] s_acceptedContentTypes =
    [
        "text/csv",
        "application/csv",
        "application/vnd.ms-excel",
    ];

    /// <summary>
    /// Reads and hashes the request body.
    /// </summary>
    /// <param name="request">The current request.</param>
    /// <param name="maxFileBytes">The largest accepted body size in bytes. Must be positive.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>
    /// A success carrying the bytes and their hash, or an <see cref="ErrorCode.UploadRejected"/>
    /// failure for an unsupported content type or a body over <paramref name="maxFileBytes"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxFileBytes"/> is not positive.</exception>
    public static async Task<Result<ImportUpload>> ReadAsync(
        HttpRequest request,
        int maxFileBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFileBytes);

        if (!IsAcceptedContentType(request.ContentType))
        {
            return Result.Failure<ImportUpload>(
                ErrorCode.UploadRejected,
                "The upload must be sent as text/csv, application/csv, or application/vnd.ms-excel.");
        }

        if (request.ContentLength is long declared && declared > maxFileBytes)
        {
            return OversizeFailure(maxFileBytes);
        }

        LimitRequestBodySize(request.HttpContext, maxFileBytes);

        byte[]? content;
        try
        {
            content = await ReadBoundedAsync(request.Body, maxFileBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            // The server's own body limit tripped first: the same expected oversize rejection.
            return OversizeFailure(maxFileBytes);
        }

        if (content is null)
        {
            return OversizeFailure(maxFileBytes);
        }

        string sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        return Result.Success(new ImportUpload(content, sha256));
    }

    /// <summary>
    /// Decides whether a <c>Content-Type</c> header value names an accepted CSV media type.
    /// Parameters such as <c>charset</c> are ignored; the comparison is case-insensitive.
    /// </summary>
    /// <param name="contentType">The raw header value, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the media type is accepted.</returns>
    public static bool IsAcceptedContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)
            || !MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? parsed)
            || !parsed.MediaType.HasValue)
        {
            return false;
        }

        foreach (string accepted in s_acceptedContentTypes)
        {
            if (string.Equals(parsed.MediaType.Value, accepted, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reads at most <paramref name="maxFileBytes"/> + 1 bytes.
    /// </summary>
    /// <returns>The bytes, or <see langword="null"/> when the stream is longer than the limit.</returns>
    private static async Task<byte[]?> ReadBoundedAsync(
        Stream body,
        int maxFileBytes,
        CancellationToken cancellationToken)
    {
        long stopAt = (long)maxFileBytes + 1;
        using var buffered = new MemoryStream();
        byte[] chunk = new byte[ReadBufferSize];

        while (buffered.Length < stopAt)
        {
            int wanted = (int)Math.Min(chunk.Length, stopAt - buffered.Length);
            int read = await body.ReadAsync(chunk.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            buffered.Write(chunk, 0, read);
        }

        return buffered.Length > maxFileBytes ? null : buffered.ToArray();
    }

    private static void LimitRequestBodySize(HttpContext httpContext, int maxFileBytes)
    {
        IHttpMaxRequestBodySizeFeature? feature = httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
        {
            feature.MaxRequestBodySize = (long)maxFileBytes + 1;
        }
    }

    private static Result<ImportUpload> OversizeFailure(int maxFileBytes)
    {
        return Result.Failure<ImportUpload>(
            ErrorCode.UploadRejected,
            $"The file is larger than the {maxFileBytes} byte limit.");
    }
}
