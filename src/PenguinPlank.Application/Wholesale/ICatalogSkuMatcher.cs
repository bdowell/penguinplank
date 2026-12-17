namespace PenguinPlank.Application.Wholesale;

/// <summary>
/// Matches parsed Willaphant order line items to catalog product variants by SKU.
/// </summary>
/// <remarks>
/// Requirement 3.1: Match parsed line items to catalog ProductVariants by exact SKU lookup.
/// Returns both successfully matched lines (position to ProductVariant.Id) and unmatched
/// reasons (position to error message) for lines that could not be matched or matched
/// multiple variants.
/// </remarks>
public interface ICatalogSkuMatcher
{
    /// <summary>
    /// Matches a list of parsed Willaphant line items to catalog product variants by SKU.
    /// </summary>
    /// <param name="lineItems">The parsed line items to match against the catalog.</param>
    /// <param name="cancellationToken">Cancellation token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="MatchResult"/> containing:
    /// <list type="bullet">
    /// <item><description>
    /// <c>MatchedLines</c>: A dictionary mapping line position (1-indexed) to the matched ProductVariant.Id.
    /// </description></item>
    /// <item><description>
    /// <c>UnmatchedReasons</c>: A dictionary mapping line position (1-indexed) to the specific reason
    /// why the line could not be matched (e.g., "No match found for SKU 'PP-CUSTOM-01'", 
    /// "SKU 'PP-BOARD-01' matches multiple variants", or "No SKU provided").
    /// </description></item>
    /// </list>
    /// </returns>
    /// <remarks>
    /// The matcher checks confirmed SKU mappings first (from EntityMapping table where Platform="Willaphant"),
    /// then performs exact SKU lookups in the ProductVariant catalog. Lines with no SKU or multiple matches
    /// are reported in UnmatchedReasons for manual review.
    /// </remarks>
    Task<MatchResult> MatchLinesToCatalogAsync(
        IReadOnlyList<ParsedWillaphantLineItem> lineItems,
        CancellationToken cancellationToken);
}
