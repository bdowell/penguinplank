namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Reduces an uploaded file name to a safe display and audit value: no directory part, no control
/// characters, and a bounded length. It is a pure function.
/// </summary>
public static class ImportFileNameSanitizer
{
    /// <summary>The longest stored file name, matching the preview header column.</summary>
    public const int MaxLength = 255;

    /// <summary>The name used when the upload supplied none that survives sanitizing.</summary>
    public const string DefaultFileName = "import.csv";

    /// <summary>Sanitizes an uploaded file name.</summary>
    /// <param name="fileName">The name supplied by the client, which may be null or contain a path.</param>
    /// <returns>A non-empty name of at most <see cref="MaxLength"/> characters.</returns>
    public static string Sanitize(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return DefaultFileName;
        }

        int lastSeparator = fileName.LastIndexOfAny(['/', '\\']);
        string leaf = lastSeparator >= 0 ? fileName[(lastSeparator + 1)..] : fileName;
        string cleaned = new string(leaf.Where(character => !char.IsControl(character)).ToArray()).Trim();
        if (cleaned.Length == 0)
        {
            return DefaultFileName;
        }

        if (cleaned.Length > MaxLength)
        {
            cleaned = cleaned[..MaxLength];
            if (char.IsHighSurrogate(cleaned[^1]))
            {
                cleaned = cleaned[..^1];
            }
        }

        return cleaned;
    }
}
