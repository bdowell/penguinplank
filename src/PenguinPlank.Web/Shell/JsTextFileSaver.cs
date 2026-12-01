using Microsoft.JSInterop;

namespace PenguinPlank.Web.Shell;

/// <summary>
/// <see cref="ITextFileSaver"/> over the <c>penguinPlankFiles.saveText</c> function in
/// <c>wwwroot/js/file-saver.js</c>, which builds a Blob and clicks a temporary download link.
/// </summary>
public sealed class JsTextFileSaver : ITextFileSaver
{
    private const string FunctionName = "penguinPlankFiles.saveText";

    private readonly IJSRuntime _jsRuntime;

    /// <summary>Initializes the saver.</summary>
    /// <param name="jsRuntime">The JavaScript runtime.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="jsRuntime"/> is <see langword="null"/>.</exception>
    public JsTextFileSaver(IJSRuntime jsRuntime)
    {
        ArgumentNullException.ThrowIfNull(jsRuntime);
        _jsRuntime = jsRuntime;
    }

    /// <inheritdoc />
    public ValueTask SaveAsync(string fileName, string text, string contentType, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        return _jsRuntime.InvokeVoidAsync(FunctionName, cancellationToken, fileName, text, contentType);
    }
}
