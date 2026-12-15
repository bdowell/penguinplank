namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The result of a vault operation that returns no value. A failure carries the <see cref="VaultStatus"/> that explains it.</summary>
public sealed record VaultResult
{
    private VaultResult(VaultStatus status)
    {
        Status = status;
    }

    /// <summary>Gets the status: <see cref="VaultStatus.Healthy"/> on success, otherwise the reason.</summary>
    public VaultStatus Status { get; }

    /// <summary>Gets a value indicating whether the operation succeeded.</summary>
    public bool Succeeded => Status == VaultStatus.Healthy;

    /// <summary>Creates a success result.</summary>
    /// <returns>The result.</returns>
    public static VaultResult Ok() => new(VaultStatus.Healthy);

    /// <summary>Creates a failure result.</summary>
    /// <param name="status">The reason; not <see cref="VaultStatus.Healthy"/>.</param>
    /// <returns>The result.</returns>
    /// <exception cref="ArgumentException"><paramref name="status"/> is <see cref="VaultStatus.Healthy"/>.</exception>
    public static VaultResult Fail(VaultStatus status)
    {
        if (status == VaultStatus.Healthy)
        {
            throw new ArgumentException("A failure needs a reason other than Healthy.", nameof(status));
        }

        return new VaultResult(status);
    }

    /// <summary>Creates a success result that carries a value.</summary>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="value">The value; not null.</param>
    /// <returns>The result.</returns>
    public static VaultResult<TValue> Ok<TValue>(TValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new VaultResult<TValue>(VaultStatus.Healthy, value);
    }

    /// <summary>Creates a failure result for an operation that would have returned a value.</summary>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="status">The reason; not <see cref="VaultStatus.Healthy"/>.</param>
    /// <returns>The result.</returns>
    /// <exception cref="ArgumentException"><paramref name="status"/> is <see cref="VaultStatus.Healthy"/>.</exception>
    public static VaultResult<TValue> Fail<TValue>(VaultStatus status)
    {
        if (status == VaultStatus.Healthy)
        {
            throw new ArgumentException("A failure needs a reason other than Healthy.", nameof(status));
        }

        return new VaultResult<TValue>(status, default);
    }
}
