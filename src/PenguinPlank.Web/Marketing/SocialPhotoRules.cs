namespace PenguinPlank.Web.Marketing;

/// <summary>
/// The checks the editor makes on a chosen photo before it is sent. The server still validates every upload
/// (allowlist, signature and the configured size limit); these checks only give a quick, clear message.
/// </summary>
public static class SocialPhotoRules
{
    /// <summary>The <c>accept</c> value for the file picker. Phones offer the camera and photo library for it.</summary>
    public const string AcceptAttribute = "image/jpeg,image/png,image/webp";

    /// <summary>The largest photo the browser will read, in bytes. The configured image limit is enforced by the server.</summary>
    public const long MaxClientBytes = 20L * 1024 * 1024;

    private static readonly string[] s_allowedContentTypes = ["image/jpeg", "image/png", "image/webp"];

    /// <summary>Checks one chosen file.</summary>
    /// <param name="fileName">The name the browser reports, used only in the message.</param>
    /// <param name="contentType">The media type the browser reports.</param>
    /// <param name="sizeBytes">The size in bytes.</param>
    /// <returns>A message that says why the file is rejected, or <see langword="null"/> when it may be uploaded.</returns>
    public static string? Validate(string fileName, string contentType, long sizeBytes)
    {
        if (!s_allowedContentTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
        {
            return $"{fileName} was not added. Choose a JPEG, PNG or WebP photo.";
        }

        if (sizeBytes <= 0)
        {
            return $"{fileName} was not added because it is empty.";
        }

        if (sizeBytes > MaxClientBytes)
        {
            return $"{fileName} was not added because it is larger than {MaxClientBytes / (1024 * 1024)} MB.";
        }

        return null;
    }
}
