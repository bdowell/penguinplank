using PenguinPlank.Application.Common;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Dashboard;

namespace PenguinPlank.Application.Dashboard;

/// <summary>
/// Validates a search request and reads one page of results (requirements 13.6 to 13.8).
/// </summary>
/// <remarks>
/// Search results contain no Owner-only field for either role, so the use case takes no actor.
/// </remarks>
public sealed class SearchUseCase
{
    private readonly ISearchReader _reader;

    /// <summary>Creates the use case with its injected boundary.</summary>
    /// <param name="reader">Reads the matching page.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reader"/> is <see langword="null"/>.</exception>
    public SearchUseCase(ISearchReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _reader = reader;
    }

    /// <summary>Searches for a term.</summary>
    /// <param name="rawTerm">The submitted term.</param>
    /// <param name="page">The requested page; the default size is 50 and the maximum is 200.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The page of hits, or a validation failure for a missing or over-long term.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="page"/> is <see langword="null"/>.</exception>
    public async Task<Result<Page<SearchResultView>>> SearchAsync(
        string? rawTerm,
        PageRequest page,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);

        Result<string> term = SearchTermPolicy.Normalize(rawTerm);
        if (term.IsFailure)
        {
            return Result.Failure<Page<SearchResultView>>(term.Error);
        }

        Page<SearchResultView> result = await _reader
            .SearchAsync(term.Value, page.Normalize(), cancellationToken)
            .ConfigureAwait(false);
        return Result.Success(result);
    }
}
