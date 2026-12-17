using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Wholesale;

/// <summary>
/// Imports a parsed and matched Willaphant order into the database.
/// </summary>
/// <remarks>
/// <para>
/// This service handles order insertion with deduplication by (Source=Willaphant, OrderNumber).
/// It inserts the order and line items into the FaireOrder/FaireOrderLine tables (which support
/// multiple order sources), and saves confirmed SKU mappings to EntityMappings for future automatic
/// matching.
/// </para>
/// <para>
/// Requirement 4.1: Import a parsed and matched Willaphant order into the database.
/// Requirement 4.2: Deduplicate by (Source=Willaphant, OrderNumber) using database unique constraint.
/// Requirement 7.1-7.3: Handle duplicate detection gracefully without error.
/// </para>
/// </remarks>
public interface IOrderImporter
{
    /// <summary>
    /// Imports a parsed Willaphant order with matched SKUs into the database.
    /// </summary>
    /// <param name="order">The parsed order extracted from an email notification.</param>
    /// <param name="matchResult">
    /// The SKU match result containing VariantIds for all order lines.
    /// All lines must be matched (no entries in UnmatchedReasons) for import to proceed.
    /// </param>
    /// <param name="cancellationToken">Cancellation token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Result{T}"/> containing the <see cref="ImportOrderResult"/> on success,
    /// or a <see cref="BusinessError"/> if the import fails due to validation errors or
    /// unexpected database issues.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The method performs the following operations in a single transaction:
    /// </para>
    /// <list type="number">
    /// <item>Checks for an existing order with the same Source (Willaphant) and OrderNumber.</item>
    /// <item>If found, returns a result with WasNewOrder=false (not an error, allows retry safety).</item>
    /// <item>If not found, inserts a new FaireOrder with Source=Willaphant.</item>
    /// <item>Inserts FaireOrderLine records for each line item with the matched VariantId.</item>
    /// <item>Saves new SKU mappings to EntityMappings (Platform="Willaphant", ExternalId=SKU, InternalId=VariantId).</item>
    /// </list>
    /// <para>
    /// Unique constraint violations on (Source, OrderNumber) are handled gracefully and
    /// treated as duplicate detection, not errors (Requirement 4.7, 7.3).
    /// </para>
    /// </remarks>
    Task<Result<ImportOrderResult>> ImportOrderAsync(
        ParsedWillaphantOrder order,
        MatchResult matchResult,
        CancellationToken cancellationToken);
}
