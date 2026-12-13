namespace PenguinPlank.Web.Marketing;

/// <summary>Browser features the social content planner needs: the clipboard and saving files.</summary>
public interface ISocialDeviceTools
{
    /// <summary>Copies text to the clipboard.</summary>
    /// <param name="text">The text to copy.</param>
    /// <returns>
    /// <see langword="true"/> when the text was copied; <see langword="false"/> when the clipboard is unavailable,
    /// so the page can select the text for the owner to copy by hand.
    /// </returns>
    Task<bool> CopyTextAsync(string text);

    /// <summary>Offers bytes to the user as a file download.</summary>
    /// <param name="fileName">The file name to suggest.</param>
    /// <param name="bytes">The file content.</param>
    /// <param name="contentType">The media type.</param>
    /// <returns>A task that completes when the download has been started.</returns>
    Task SaveBytesAsync(string fileName, byte[] bytes, string contentType);
}
