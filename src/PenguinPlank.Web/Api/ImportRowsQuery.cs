namespace PenguinPlank.Web.Api;

/// <summary>Filters and paging for reading the rows of an import preview.</summary>
/// <param name="Outcome">The outcome name to filter by ("Create", "Update", "Unchanged", "Skipped", "Error"), or <see langword="null"/>.</param>
/// <param name="Severity">The severity name to filter by ("Info", "Warning", "Error"), or <see langword="null"/>.</param>
/// <param name="Page">The one-based page number; the server default applies when omitted.</param>
/// <param name="PageSize">The requested page size; the server clamps it.</param>
public sealed record ImportRowsQuery(string? Outcome = null, string? Severity = null, int? Page = null, int? PageSize = null)
{
    /// <summary>Builds the query string including the leading <c>?</c>, or an empty string.</summary>
    /// <returns>The query string.</returns>
    public string ToQueryString() => QueryStringBuilder.Build(
    [
        new("outcome", Outcome),
        new("severity", Severity),
        new("page", QueryStringBuilder.Number(Page)),
        new("pageSize", QueryStringBuilder.Number(PageSize)),
    ]);
}
