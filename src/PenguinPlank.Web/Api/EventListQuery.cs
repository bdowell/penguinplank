namespace PenguinPlank.Web.Api;

/// <summary>Filters for <c>GET /api/v1/events</c>.</summary>
public sealed record EventListQuery
{
    /// <summary>Gets the event status filter.</summary>
    public string? Status { get; init; }

    /// <summary>Gets the first local start date included.</summary>
    public DateOnly? StartFrom { get; init; }

    /// <summary>Gets the last local start date included.</summary>
    public DateOnly? StartTo { get; init; }

    /// <summary>Gets the paging options.</summary>
    public PagingOptions Paging { get; init; } = new();

    /// <summary>Builds the query string, including the leading <c>?</c> when non-empty.</summary>
    /// <returns>The query string.</returns>
    public string ToQueryString() => QueryStringBuilder.Build(
    [
        new("status", Status),
        new("startFrom", QueryStringBuilder.Date(StartFrom)),
        new("startTo", QueryStringBuilder.Date(StartTo)),
        .. Paging.ToParameters(),
    ]);
}
