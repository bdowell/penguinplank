namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// A write-only, non-seekable stream that collects synchronous writes in memory until
/// <see cref="DrainAsync"/> copies them to a target with an asynchronous write. It lets a library that finishes its output
/// with synchronous writes feed a response body that only accepts asynchronous ones.
/// </summary>
internal sealed class DrainableWriteStream : Stream
{
    private readonly MemoryStream _buffer = new();

    /// <inheritdoc />
    public override bool CanRead => false;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => true;

    /// <inheritdoc />
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc />
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>Writes everything collected so far to <paramref name="target"/> and empties the buffer.</summary>
    /// <param name="target">The stream that receives the bytes.</param>
    /// <param name="cancellationToken">A token to cancel the write.</param>
    /// <returns>A task that completes when the bytes are written.</returns>
    public async Task DrainAsync(Stream target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (_buffer.Length == 0)
        {
            return;
        }

        await target.WriteAsync(_buffer.GetBuffer().AsMemory(0, (int)_buffer.Length), cancellationToken).ConfigureAwait(false);
        _buffer.SetLength(0);
    }

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => _buffer.Write(buffer, offset, count);

    /// <inheritdoc />
    public override void Write(ReadOnlySpan<byte> buffer) => _buffer.Write(buffer);

    /// <inheritdoc />
    public override void Flush()
    {
        // Nothing to flush: the bytes stay in memory until they are drained.
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _buffer.Dispose();
        }

        base.Dispose(disposing);
    }
}
