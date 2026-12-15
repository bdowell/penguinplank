namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The result of a vault operation that returns a value. The value exists only on success.</summary>
/// <typeparam name="TValue">The value type.</typeparam>
public sealed class VaultResult<TValue>
{
    private readonly TValue? _value;

    internal VaultResult(VaultStatus status, TValue? value)
    {
        Status = status;
        _value = value;
    }

    /// <summary>Gets the status: <see cref="VaultStatus.Healthy"/> on success, otherwise the reason.</summary>
    public VaultStatus Status { get; }

    /// <summary>Gets a value indicating whether the operation succeeded.</summary>
    public bool Succeeded => Status == VaultStatus.Healthy;

    /// <summary>Gets the value.</summary>
    /// <exception cref="InvalidOperationException">The operation failed.</exception>
    public TValue Value =>
        Succeeded && _value is not null
            ? _value
            : throw new InvalidOperationException("A failed vault result has no value.");
}
