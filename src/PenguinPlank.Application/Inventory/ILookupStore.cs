namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The read-only persistence boundary for SKU, barcode, and piece-code lookup (requirement 11).
/// </summary>
/// <remarks>
/// Implementations must not write. They match the normalized code exactly and without case sensitivity, and
/// they try a variant SKU first, then a variant barcode, then a piece code.
/// </remarks>
public interface ILookupStore
{
    /// <summary>Finds the item a normalized code identifies.</summary>
    /// <param name="normalizedCode">A code produced by <see cref="LookupCodeNormalizer.Normalize"/>.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The matched item, or <see langword="null"/> when nothing matches.</returns>
    Task<LookupResult?> FindAsync(string normalizedCode, CancellationToken cancellationToken);
}
