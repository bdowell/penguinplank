namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// An open handle on stored prepared-image bytes. The holder reads <see cref="Content"/> and disposes the handle. No
/// path, storage key or other file-system detail is exposed.
/// </summary>
public sealed class PreparedImageHandle : IAsyncDisposable
{
    /// <summary>Creates a handle.</summary>
    /// <param name="content">A readable stream over the bytes. The handle takes ownership.</param>
    /// <param name="sizeBytes">The size in bytes.</param>
    /// <param name="sha256">The recorded SHA-256 of the bytes.</param>
    public PreparedImageHandle(Stream content, long sizeBytes, string sha256)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        Content = content;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
    }

    /// <summary>Gets the readable stream.</summary>
    public Stream Content { get; }

    /// <summary>Gets the size in bytes.</summary>
    public long SizeBytes { get; }

    /// <summary>Gets the recorded SHA-256 of the bytes.</summary>
    public string Sha256 { get; }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}
