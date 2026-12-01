namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>Pure expiry rules for stored import previews (catalog-csv-import requirement 8.15 and preview retention).</summary>
public static class ImportPreviewLifetime
{
    /// <summary>Computes when a preview expires.</summary>
    /// <param name="createdAtUtc">When the preview was created.</param>
    /// <param name="retention">How long the preview is kept; must not be negative.</param>
    /// <returns>The expiry instant.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="retention"/> is negative.</exception>
    public static DateTimeOffset ExpiresAt(DateTimeOffset createdAtUtc, TimeSpan retention)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(retention, TimeSpan.Zero);
        return createdAtUtc + retention;
    }

    /// <summary>Determines whether a preview has expired.</summary>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="expiresAtUtc">The expiry instant.</param>
    /// <returns><see langword="true"/> when now is at or after the expiry.</returns>
    public static bool IsExpired(DateTimeOffset nowUtc, DateTimeOffset expiresAtUtc)
    {
        return nowUtc >= expiresAtUtc;
    }
}
