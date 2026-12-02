namespace PenguinPlank.Web.Api;

/// <summary>
/// Holds the idempotency key of one pending user command so a user-initiated retry after an unknown
/// outcome reuses it (requirements 16.5, 16.8), while a changed, succeeded, or definitively rejected
/// command gets a new key. This is the single client-side key mechanism shared by the Phase B pages.
/// </summary>
public sealed class CommandKeyTracker
{
    private readonly IIdempotencyKeyGenerator _keyGenerator;
    private string? _signature;
    private string? _key;

    /// <summary>Initializes a new instance of the <see cref="CommandKeyTracker"/> class.</summary>
    /// <param name="keyGenerator">Supplies new idempotency keys.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="keyGenerator"/> is <see langword="null"/>.</exception>
    public CommandKeyTracker(IIdempotencyKeyGenerator keyGenerator)
    {
        ArgumentNullException.ThrowIfNull(keyGenerator);
        _keyGenerator = keyGenerator;
    }

    /// <summary>Gets the key held for a retry, or <see langword="null"/> when none is held.</summary>
    public string? PendingKey => _key;

    /// <summary>Returns whether a failure leaves it unknown whether the server applied the command.</summary>
    /// <param name="kind">The failure category.</param>
    /// <returns><see langword="true"/> when the same key must be reused on retry.</returns>
    public static bool IsOutcomeUnknown(ApiErrorKind kind) =>
        kind is ApiErrorKind.Connectivity or ApiErrorKind.Server or ApiErrorKind.Unexpected or ApiErrorKind.RateLimited;

    /// <summary>Gets the key to send for a command, reusing the held key only for an identical command.</summary>
    /// <param name="signature">A value that is equal for equal commands.</param>
    /// <returns>The idempotency key.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="signature"/> is blank.</exception>
    public string KeyFor(string signature)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signature);
        if (_key is null || !string.Equals(_signature, signature, StringComparison.Ordinal))
        {
            _key = _keyGenerator.NewKey();
            _signature = signature;
        }

        return _key;
    }

    /// <summary>Updates the held key after a command finished.</summary>
    /// <param name="error">The failure of the send, or <see langword="null"/> after a success.</param>
    /// <remarks>
    /// The key is kept only when the outcome is unknown (see <see cref="IsOutcomeUnknown"/>), so a retry
    /// cannot apply the command twice. A success or a definite rejection, including a stale version, releases it.
    /// </remarks>
    public void Record(ApiError? error)
    {
        if (error is null || !IsOutcomeUnknown(error.Kind))
        {
            Discard();
        }
    }

    /// <summary>Releases the key because the user changed or abandoned the command.</summary>
    public void Discard()
    {
        _key = null;
        _signature = null;
    }
}
