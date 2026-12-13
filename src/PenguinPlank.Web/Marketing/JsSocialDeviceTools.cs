using Microsoft.JSInterop;

namespace PenguinPlank.Web.Marketing;

/// <summary>
/// <see cref="ISocialDeviceTools"/> over <c>penguinPlankFiles.copyText</c> and <c>penguinPlankFiles.saveBytes</c>
/// in <c>wwwroot/js/file-saver.js</c>.
/// </summary>
/// <remarks>
/// A <c>byte[]</c> argument reaches JavaScript as a <c>Uint8Array</c> without base64 encoding (.NET 6 and later),
/// which the script wraps in a Blob. That is simple and fast enough for photos of up to 20 MB in WebAssembly.
/// The script also accepts a base64 string.
/// </remarks>
public sealed class JsSocialDeviceTools : ISocialDeviceTools
{
    private const string CopyFunction = "penguinPlankFiles.copyText";
    private const string SaveBytesFunction = "penguinPlankFiles.saveBytes";

    private readonly IJSRuntime _jsRuntime;

    /// <summary>Initializes the tools.</summary>
    /// <param name="jsRuntime">The JavaScript runtime.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="jsRuntime"/> is <see langword="null"/>.</exception>
    public JsSocialDeviceTools(IJSRuntime jsRuntime)
    {
        ArgumentNullException.ThrowIfNull(jsRuntime);
        _jsRuntime = jsRuntime;
    }

    /// <inheritdoc />
    public async Task<bool> CopyTextAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return await _jsRuntime.InvokeAsync<bool>(CopyFunction, text).ConfigureAwait(false);
        }
        catch (JSException)
        {
            // The script failed before it could report: treat it as an unavailable clipboard.
            return false;
        }
    }

    /// <inheritdoc />
    public async Task SaveBytesAsync(string fileName, byte[] bytes, string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        await _jsRuntime.InvokeVoidAsync(SaveBytesFunction, fileName, bytes, contentType).ConfigureAwait(false);
    }
}
