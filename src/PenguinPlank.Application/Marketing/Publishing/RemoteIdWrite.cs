namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// Remote identifiers the platform returned, committed in their own write before any later step. Each value is
/// write-once: repeating the same value is accepted, a different value is a conflict. The post URL is stored as
/// returned (it is never assumed reconstructible from the post id) and is kept independently of prepared-image retention.
/// </summary>
public sealed record RemoteIdWrite
{
    /// <summary>The longest remote identifier, in characters.</summary>
    public const int MaximumIdLength = 128;

    /// <summary>The longest post URL, in characters.</summary>
    public const int MaximumUrlLength = 2048;

    /// <summary>Creates a remote-id write. At least one value must be present.</summary>
    /// <param name="containerId">The Instagram container id, or <see langword="null"/>.</param>
    /// <param name="postId">The post or media id, or <see langword="null"/>.</param>
    /// <param name="postUrl">The https post URL as the platform returned it, or <see langword="null"/>.</param>
    /// <param name="containerReadyAtUtc">When the container became ready, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentException">No value is present, an identifier is blank or too long, or the URL is not an absolute https URL within the length limit.</exception>
    public RemoteIdWrite(string? containerId, string? postId, string? postUrl, DateTimeOffset? containerReadyAtUtc = null)
    {
        if (containerId is null && postId is null && postUrl is null && containerReadyAtUtc is null)
        {
            throw new ArgumentException("A remote-id write needs at least one value.", nameof(containerId));
        }

        ContainerId = RequireId(containerId, nameof(containerId));
        PostId = RequireId(postId, nameof(postId));
        PostUrl = RequireUrl(postUrl);
        ContainerReadyAtUtc = containerReadyAtUtc;
    }

    /// <summary>Gets the Instagram container id.</summary>
    public string? ContainerId { get; }

    /// <summary>Gets the post or media id.</summary>
    public string? PostId { get; }

    /// <summary>Gets the post URL.</summary>
    public string? PostUrl { get; }

    /// <summary>Gets when the container became ready.</summary>
    public DateTimeOffset? ContainerReadyAtUtc { get; }

    private static string? RequireId(string? value, string parameterName)
    {
        if (value is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(value) || value.Length > MaximumIdLength)
        {
            throw new ArgumentException("A remote id must not be blank and must fit the column.", parameterName);
        }

        return value;
    }

    private static string? RequireUrl(string? value)
    {
        if (value is null)
        {
            return null;
        }

        bool isHttps = Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps;
        if (!isHttps || value.Length > MaximumUrlLength)
        {
            throw new ArgumentException("A post URL must be an absolute https URL that fits the column.", nameof(value));
        }

        return value;
    }
}
