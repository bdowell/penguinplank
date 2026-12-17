namespace PenguinPlank.Application.Wholesale;

/// <summary>
/// Result of matching parsed order line items to catalog product variants by SKU.
/// </summary>
/// <param name="MatchedLines">
/// Dictionary mapping line position (1-indexed) to the matched ProductVariant.Id.
/// </param>
/// <param name="UnmatchedReasons">
/// Dictionary mapping line position (1-indexed) to the reason why the line could not be matched.
/// Example reasons: "No match found for SKU 'PP-CUSTOM-01'", 
/// "SKU 'PP-BOARD-01' matches multiple variants: Variant A, Variant B", "No SKU provided".
/// </param>
public sealed record MatchResult(
    IReadOnlyDictionary<int, Guid> MatchedLines,
    IReadOnlyDictionary<int, string> UnmatchedReasons);
