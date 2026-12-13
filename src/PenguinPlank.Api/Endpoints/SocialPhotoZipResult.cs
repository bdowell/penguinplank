using System.Buffers;
using System.IO.Compression;
using PenguinPlank.Application.Marketing;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Streams a draft's photos as a zip straight to the response, one chunk at a time and without compression (photos are
/// already compressed). Entries are named by the ordered file names and are written in order. Every opened file is
/// disposed when the response ends, including when the client disconnects.
/// </summary>
/// <remarks>
/// <see cref="ZipArchive"/> finishes an entry (its data descriptor) and the archive (its directory) with synchronous
/// writes, and the server refuses synchronous writes to a response. So the archive writes into a small in-memory sink and
/// this result drains the sink to the response with asynchronous writes after every chunk. Memory use stays at one chunk
/// plus the zip bookkeeping, and no thread blocks on the network.
/// </remarks>
internal sealed class SocialPhotoZipResult : IResult
{
    private const int ChunkSize = 81920;

    private readonly IReadOnlyList<SocialPhotoFile> _files;
    private readonly string _downloadName;

    /// <summary>Initializes the result.</summary>
    /// <param name="files">The opened photos in order. This result disposes them.</param>
    /// <param name="downloadName">The zip file name.</param>
    public SocialPhotoZipResult(IReadOnlyList<SocialPhotoFile> files, string downloadName)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(downloadName);
        _files = files;
        _downloadName = downloadName;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        byte[] chunk = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            CancellationToken cancellationToken = httpContext.RequestAborted;
            Stream body = httpContext.Response.Body;
            SocialPhotoResponseHeaders.Apply(httpContext.Response, _downloadName, asAttachment: true);
            httpContext.Response.ContentType = "application/zip";

            using var sink = new DrainableWriteStream();
            using (var archive = new ZipArchive(sink, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (SocialPhotoFile file in _files)
                {
                    ZipArchiveEntry entry = archive.CreateEntry(file.FileName, CompressionLevel.NoCompression);
#pragma warning disable CA1849 // The entry stream only writes into the in-memory sink; the sink is drained asynchronously below.
                    using (Stream target = entry.Open())
                    {
                        int read;
                        while ((read = await file.Content.Stream.ReadAsync(chunk.AsMemory(0, ChunkSize), cancellationToken).ConfigureAwait(false)) > 0)
                        {
                            target.Write(chunk, 0, read);
                            await sink.DrainAsync(body, cancellationToken).ConfigureAwait(false);
                        }
                    }
#pragma warning restore CA1849

                    await sink.DrainAsync(body, cancellationToken).ConfigureAwait(false);
                }
            }

            // Disposing the archive wrote the central directory into the sink.
            await sink.DrainAsync(body, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
            foreach (SocialPhotoFile file in _files)
            {
                file.Dispose();
            }
        }
    }
}
