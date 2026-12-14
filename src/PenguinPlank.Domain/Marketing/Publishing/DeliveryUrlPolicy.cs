namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Computes Delivery URL expiry and decides whether a link may be served. Time is an input.</summary>
public static class DeliveryUrlPolicy
{
    /// <summary>Computes when a link issued at <paramref name="issuedAt"/> expires.</summary>
    /// <param name="issuedAt">The issue instant.</param>
    /// <param name="window">The configured delivery window. Must be positive.</param>
    /// <returns>The issue instant plus the window.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="window"/> is zero or negative.</exception>
    public static DateTimeOffset ExpiresAt(DateTimeOffset issuedAt, TimeSpan window)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);

        return issuedAt + window;
    }

    /// <summary>Decides whether a link may serve its image now.</summary>
    /// <param name="link">The link facts.</param>
    /// <param name="now">The current instant.</param>
    /// <returns>
    /// True only when the link is not revoked, its image is not purged and <paramref name="now"/> is strictly before the expiry
    /// (the expiry instant itself is not served). The caller must answer every false the same way, so the cases are not distinguished.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="link"/> is null.</exception>
    public static bool IsServable(DeliveryLink link, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(link);

        return !link.IsRevoked && !link.IsImagePurged && now < link.ExpiresAtUtc;
    }
}
