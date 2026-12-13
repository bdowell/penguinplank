using PenguinPlank.Web.Marketing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// A recording <see cref="ISocialDeviceTools"/> for component tests.
/// </summary>
/// <remarks>
/// <see cref="CopyTextAsync"/> records every text it is given in <see cref="CopiedTexts"/> and answers
/// <see cref="ClipboardAvailable"/>; set that to <see langword="false"/> to simulate a browser without clipboard access.
/// A text is recorded even when the clipboard is unavailable, so a test can assert the attempt. <see cref="SaveBytesAsync"/>
/// records each file in <see cref="SavedFiles"/> and throws <see cref="SaveFailure"/> when it is set.
/// </remarks>
internal sealed class FakeSocialDeviceTools : ISocialDeviceTools
{
    /// <summary>Gets the texts passed to <see cref="CopyTextAsync"/>, in order.</summary>
    public List<string> CopiedTexts { get; } = [];

    /// <summary>Gets the files passed to <see cref="SaveBytesAsync"/>, in order.</summary>
    public List<SavedFile> SavedFiles { get; } = [];

    /// <summary>Gets or sets whether <see cref="CopyTextAsync"/> reports success.</summary>
    public bool ClipboardAvailable { get; set; } = true;

    /// <summary>Gets or sets an exception <see cref="SaveBytesAsync"/> throws after recording the file.</summary>
    public Exception? SaveFailure { get; set; }

    public Task<bool> CopyTextAsync(string text)
    {
        CopiedTexts.Add(text);
        return Task.FromResult(ClipboardAvailable);
    }

    public Task SaveBytesAsync(string fileName, byte[] bytes, string contentType)
    {
        SavedFiles.Add(new SavedFile(fileName, bytes, contentType));
        return SaveFailure is null ? Task.CompletedTask : Task.FromException(SaveFailure);
    }

    /// <summary>A file passed to <see cref="SaveBytesAsync"/>.</summary>
    /// <param name="FileName">The suggested name.</param>
    /// <param name="Bytes">The content.</param>
    /// <param name="ContentType">The media type.</param>
    internal sealed record SavedFile(string FileName, byte[] Bytes, string ContentType);
}
