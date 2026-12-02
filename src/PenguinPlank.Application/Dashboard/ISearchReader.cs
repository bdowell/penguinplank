using PenguinPlank.Application.Common;

namespace PenguinPlank.Application.Dashboard;

/// <summary>Reads one page of search results with server-side filtering, sorting, and counting (requirements 13.6, 13.7).</summary>
public interface ISearchReader
{
    /// <summary>Finds records whose SKU, piece code, product name, or Event name contains a literal term.</summary>
    /// <param name="term">The validated, trimmed term. It is matched literally; implementations must not treat it as a pattern.</param>
    /// <param name="page">The requested page. Implementations normalize it.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The page of hits in a stable order, with the total number of matches.</returns>
    Task<Page<SearchResultView>> SearchAsync(string term, PageRequest page, CancellationToken cancellationToken);
}
