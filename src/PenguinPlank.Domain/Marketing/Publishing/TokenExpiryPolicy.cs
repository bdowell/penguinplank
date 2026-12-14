namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Evaluates the Meta token expiry. Time and both windows are inputs. The Data Protection certificate warning days are a
/// separate concern, see <see cref="CertificateExpiryPolicy"/>, and Meta's data-access expiry is not an input here.
/// </summary>
public static class TokenExpiryPolicy
{
    /// <summary>Evaluates the connection state implied by a token's stored expiry and last known validity.</summary>
    /// <param name="expiresAtUtc">The stored token expiry, or <see langword="null"/> when Meta did not report one.</param>
    /// <param name="lastValidityKnownInvalid">True when Meta last reported the token invalid.</param>
    /// <param name="now">The current instant.</param>
    /// <param name="warningWindow">How long before expiry the Owner is warned. Must not be negative.</param>
    /// <param name="renewalWindow">
    /// How long before expiry the connection flips to NeedsRenewal. Must not be negative or longer than the warning window.
    /// </param>
    /// <returns>
    /// NeedsRenewal when Meta reported the token invalid, the expiry has been reached (the expiry instant itself is expired), or the
    /// remaining time is at most the renewal window. Active with a warning when the remaining time is at most the warning window.
    /// Otherwise Active. An unknown expiry is Active unless Meta reported the token invalid.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">A window is negative.</exception>
    /// <exception cref="ArgumentException"><paramref name="renewalWindow"/> is longer than <paramref name="warningWindow"/>.</exception>
    public static TokenExpiryStatus Evaluate(
        DateTimeOffset? expiresAtUtc,
        bool lastValidityKnownInvalid,
        DateTimeOffset now,
        TimeSpan warningWindow,
        TimeSpan renewalWindow)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(warningWindow, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(renewalWindow, TimeSpan.Zero);
        if (renewalWindow > warningWindow)
        {
            throw new ArgumentException("The renewal window must not be longer than the warning window.", nameof(renewalWindow));
        }

        if (expiresAtUtc is not { } expiry)
        {
            return lastValidityKnownInvalid
                ? new TokenExpiryStatus(TokenExpiryState.InvalidatedByMeta, ConnectionState.NeedsRenewal, null, null)
                : new TokenExpiryStatus(TokenExpiryState.ExpiryUnknown, ConnectionState.Active, null, null);
        }

        TimeSpan remaining = expiry - now;
        if (lastValidityKnownInvalid)
        {
            return new TokenExpiryStatus(
                TokenExpiryState.InvalidatedByMeta,
                ConnectionState.NeedsRenewal,
                expiry,
                remaining > TimeSpan.Zero ? WholeDaysLeft(remaining) : null);
        }

        if (remaining <= TimeSpan.Zero)
        {
            return new TokenExpiryStatus(TokenExpiryState.Expired, ConnectionState.NeedsRenewal, expiry, null);
        }

        int daysLeft = WholeDaysLeft(remaining);
        if (remaining <= renewalWindow)
        {
            return new TokenExpiryStatus(TokenExpiryState.RenewalWindow, ConnectionState.NeedsRenewal, expiry, daysLeft);
        }

        return remaining <= warningWindow
            ? new TokenExpiryStatus(TokenExpiryState.ActiveWarning, ConnectionState.Active, expiry, daysLeft)
            : new TokenExpiryStatus(TokenExpiryState.Active, ConnectionState.Active, expiry, daysLeft);
    }

    private static int WholeDaysLeft(TimeSpan remaining) => (int)Math.Min(int.MaxValue, Math.Ceiling(remaining.TotalDays));
}
