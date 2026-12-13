using Microsoft.Net.Http.Headers;

namespace PenguinPlank.Api.Endpoints;

/// <summary>The response headers every draft photo response carries.</summary>
internal static class SocialPhotoResponseHeaders
{
    /// <summary>Marks the response private, uncacheable and not sniffable, and names the download.</summary>
    /// <param name="response">The response.</param>
    /// <param name="fileName">The ordered file name.</param>
    /// <param name="asAttachment"><see langword="true"/> to force a download; otherwise the image shows in place.</param>
    public static void Apply(HttpResponse response, string fileName, bool asAttachment)
    {
        ArgumentNullException.ThrowIfNull(response);
        var disposition = new ContentDispositionHeaderValue(asAttachment ? "attachment" : "inline");
        disposition.SetHttpFileName(fileName);
        response.Headers.ContentDisposition = disposition.ToString();
        response.Headers.CacheControl = "private, no-store";
        response.Headers.XContentTypeOptions = "nosniff";
    }
}
