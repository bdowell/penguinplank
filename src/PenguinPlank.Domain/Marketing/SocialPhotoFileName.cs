using System.Globalization;
using System.Text;

namespace PenguinPlank.Domain.Marketing;

/// <summary>Builds the ordered download file name of a draft photo. The client's file name is never used.</summary>
public static class SocialPhotoFileName
{
    private const int MaxSlugLength = 40;
    private const string EmptySlug = "post";

    /// <summary>Builds a name such as "01-cherry-cutting-board.jpg".</summary>
    /// <param name="position">The 1-based position of the photo.</param>
    /// <param name="sourceLabel">The public source label, turned into a slug.</param>
    /// <param name="mimeType">The photo's MIME type: image/jpeg, image/png or image/webp.</param>
    /// <returns>The file name.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The position is below 1.</exception>
    /// <exception cref="ArgumentException">The MIME type is not supported.</exception>
    public static string For(int position, string sourceLabel, string mimeType)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(position, 1);

        string extension = ExtensionFor(mimeType);
        string slug = Slugify(sourceLabel);
        return position.ToString("00", CultureInfo.InvariantCulture) + "-" + slug + "." + extension;
    }

    private static string ExtensionFor(string? mimeType)
    {
        return mimeType?.Trim().ToUpperInvariant() switch
        {
            "IMAGE/JPEG" => "jpg",
            "IMAGE/PNG" => "png",
            "IMAGE/WEBP" => "webp",
            _ => throw new ArgumentException("The MIME type is not a supported image type.", nameof(mimeType)),
        };
    }

    private static string Slugify(string? label)
    {
        var builder = new StringBuilder();
        bool pendingHyphen = false;

        foreach (char character in label ?? string.Empty)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                if (pendingHyphen && builder.Length > 0)
                {
                    builder.Append('-');
                }

                builder.Append(char.ToLowerInvariant(character));
                pendingHyphen = false;
            }
            else
            {
                pendingHyphen = true;
            }
        }

        string slug = builder.Length > MaxSlugLength
            ? builder.ToString(0, MaxSlugLength).TrimEnd('-')
            : builder.ToString();

        return slug.Length == 0 ? EmptySlug : slug;
    }
}
