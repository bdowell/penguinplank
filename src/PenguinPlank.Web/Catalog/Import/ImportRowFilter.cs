using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>The outcome and severity filters of the row list. A <see langword="null"/> value means no filter.</summary>
/// <param name="Outcome">The outcome to show, or <see langword="null"/> for all.</param>
/// <param name="Severity">The severity to show, or <see langword="null"/> for all.</param>
public sealed record ImportRowFilter(string? Outcome = null, string? Severity = null)
{
    /// <summary>Gets a value indicating whether any filter is set.</summary>
    public bool IsActive => Outcome is not null || Severity is not null;

    /// <summary>Builds the server query for one page of rows.</summary>
    /// <param name="page">The one-based page number.</param>
    /// <param name="pageSize">The page size, or <see langword="null"/> for the server default.</param>
    /// <returns>The query.</returns>
    public ImportRowsQuery ToQuery(int page, int? pageSize = null) => new(Outcome, Severity, page, pageSize);
}
