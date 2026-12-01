namespace PenguinPlank.Web.Api;

/// <summary>The options sent in the query string when uploading a Shopify CSV for preview.</summary>
/// <param name="ConnectionId">The Shopify connection to plan against.</param>
/// <param name="UnitOfMeasure">The unit of measure for new variants, or <see langword="null"/> for the server default.</param>
/// <param name="IncludeArchived">Whether archived Shopify products are included.</param>
/// <param name="FileName">The name of the uploaded file, or <see langword="null"/>.</param>
public sealed record ImportPreviewUploadOptions(
    Guid ConnectionId,
    string? UnitOfMeasure = null,
    bool IncludeArchived = false,
    string? FileName = null)
{
    /// <summary>Builds the query string including the leading <c>?</c>.</summary>
    /// <returns>The query string.</returns>
    public string ToQueryString() => QueryStringBuilder.Build(
    [
        new("connectionId", QueryStringBuilder.Id(ConnectionId)),
        new("unitOfMeasure", UnitOfMeasure),
        new("includeArchived", QueryStringBuilder.Flag(IncludeArchived)),
        new("fileName", FileName),
    ]);
}
