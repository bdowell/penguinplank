using System.Diagnostics;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The ciphertext a vault produced for a secret. It is opaque to Application code: only the vault that made it can read
/// it back. A store persists these bytes and nothing else about the token.
/// </summary>
[DebuggerDisplay("[ciphertext]")]
public sealed class ProtectedToken
{
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly byte[] _bytes;

    /// <summary>Creates a protected token from ciphertext bytes. The bytes are copied.</summary>
    /// <param name="ciphertext">The ciphertext; not empty.</param>
    /// <exception cref="ArgumentException">The ciphertext is empty.</exception>
    public ProtectedToken(ReadOnlySpan<byte> ciphertext)
    {
        if (ciphertext.IsEmpty)
        {
            throw new ArgumentException("The ciphertext must not be empty.", nameof(ciphertext));
        }

        _bytes = ciphertext.ToArray();
    }

    /// <summary>Gets the ciphertext length in bytes.</summary>
    public int Length => _bytes.Length;

    /// <summary>Returns a copy of the ciphertext for persistence.</summary>
    /// <returns>A new array.</returns>
    public byte[] ToArray() => (byte[])_bytes.Clone();

    /// <summary>Returns a fixed marker, never the bytes.</summary>
    /// <returns>The marker text.</returns>
    public override string ToString() => "[ciphertext]";
}
