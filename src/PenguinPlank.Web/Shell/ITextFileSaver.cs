namespace PenguinPlank.Web.Shell;

/// <summary>Offers text the browser holds in memory to the user as a file download.</summary>
public interface ITextFileSaver
{
    /// <summary>Saves text as a file through the browser.</summary>
    /// <param name="fileName">The suggested file name.</param>
    /// <param name="text">The file content.</param>
    /// <param name="contentType">The MIME type, for example <c>text/csv</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the download has been started.</returns>
    ValueTask SaveAsync(string fileName, string text, string contentType, CancellationToken cancellationToken = default);
}
