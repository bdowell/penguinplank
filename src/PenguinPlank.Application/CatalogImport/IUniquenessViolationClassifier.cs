namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Recognizes a database uniqueness violation (duplicate SKU, barcode, or external key) raised by a write that
/// passed the application's own checks because of a concurrent change, so the import apply can reject the failing
/// row instead of failing with an unexpected error (catalog-csv-import requirement 8.6).
/// </summary>
public interface IUniquenessViolationClassifier
{
    /// <summary>Reports whether <paramref name="exception"/> is a database uniqueness violation.</summary>
    /// <param name="exception">The exception raised by a write.</param>
    /// <returns><see langword="true"/> when the exception reports a duplicate key.</returns>
    bool IsUniquenessViolation(Exception exception);
}
