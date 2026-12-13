using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Marketing;

/// <summary>Validates a hand-recorded channel status and its optional live post URL.</summary>
public static class SocialStatusPolicy
{
    /// <summary>The longest post URL accepted.</summary>
    public const int MaxPostUrlLength = 2048;

    /// <summary>Trims a post URL and treats a blank one as absent.</summary>
    /// <param name="postUrl">The URL as entered.</param>
    /// <returns>The trimmed URL, or <see langword="null"/> when blank.</returns>
    public static string? Normalize(string? postUrl)
    {
        string? trimmed = postUrl?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>Checks a status and post URL, and returns the URL to store.</summary>
    /// <param name="status">The status being recorded.</param>
    /// <param name="postUrl">The optional live post URL.</param>
    /// <returns>
    /// On success, the URL to store: trimmed, or <see langword="null"/> when blank or when the status is Draft
    /// (a Draft has no live post, so any URL is cleared and not validated). A Validation failure when the URL is
    /// not an absolute https URL of at most <see cref="MaxPostUrlLength"/> characters, or the status is undefined.
    /// </returns>
    public static Result<string?> Validate(SocialChannelStatus status, string? postUrl)
    {
        if (!Enum.IsDefined(status))
        {
            return Result.Failure<string?>(ErrorCode.Validation, "The status is not recognized.");
        }

        if (status == SocialChannelStatus.Draft)
        {
            return Result.Success<string?>(null);
        }

        string? url = Normalize(postUrl);
        if (url is null)
        {
            return Result.Success<string?>(null);
        }

        if (url.Length > MaxPostUrlLength)
        {
            return Result.Failure<string?>(
                ErrorCode.Validation,
                "The post URL must be at most 2048 characters.");
        }

        bool isHttps = Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed)
            && string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
            && !string.IsNullOrEmpty(parsed.Host);

        return isHttps
            ? Result.Success<string?>(url)
            : Result.Failure<string?>(ErrorCode.Validation, "The post URL must be an absolute https URL.");
    }
}
