using System.Globalization;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The SHA-256 hash of a delivery token. Only the hash is ever stored or passed to a store; the token itself is not.
/// </summary>
public sealed record DeliveryTokenHash
{
    /// <summary>The hash length in bytes.</summary>
    public const int ByteLength = 32;

    private DeliveryTokenHash(string hex)
    {
        Hex = hex;
    }

    /// <summary>Gets the lower-case hexadecimal form.</summary>
    public string Hex { get; }

    /// <summary>Creates a hash value from raw bytes.</summary>
    /// <param name="hash">Exactly 32 bytes.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentException">The length is not 32 bytes.</exception>
    public static DeliveryTokenHash FromBytes(ReadOnlySpan<byte> hash)
    {
        if (hash.Length != ByteLength)
        {
            throw new ArgumentException("A delivery token hash is exactly 32 bytes.", nameof(hash));
        }

        return new DeliveryTokenHash(Convert.ToHexString(hash).ToLower(CultureInfo.InvariantCulture));
    }

    /// <summary>Gets the raw bytes.</summary>
    /// <returns>A new 32-byte array.</returns>
    public byte[] ToBytes() => Convert.FromHexString(Hex);
}
