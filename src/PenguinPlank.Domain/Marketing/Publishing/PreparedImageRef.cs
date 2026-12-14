using System.Globalization;

namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>A reference to a stored prepared image, bound to its content by a SHA-256 checksum.</summary>
public sealed record PreparedImageRef
{
    private const int Sha256HexLength = 64;

    /// <summary>Creates the reference.</summary>
    /// <param name="id">The prepared image identifier. Must not be empty.</param>
    /// <param name="sha256">The SHA-256 of the image bytes as 64 hexadecimal characters. Stored in lower case.</param>
    /// <exception cref="ArgumentException">The identifier is empty or the checksum is not 64 hexadecimal characters.</exception>
    public PreparedImageRef(Guid id, string sha256)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("The prepared image identifier must not be empty.", nameof(id));
        }

        ArgumentNullException.ThrowIfNull(sha256);
        if (sha256.Length != Sha256HexLength || !IsHex(sha256))
        {
            throw new ArgumentException("The checksum must be 64 hexadecimal characters.", nameof(sha256));
        }

        Id = id;
        Sha256 = sha256.ToLower(CultureInfo.InvariantCulture);
    }

    /// <summary>Gets the prepared image identifier.</summary>
    public Guid Id { get; }

    /// <summary>Gets the lower-case hexadecimal SHA-256 of the image bytes.</summary>
    public string Sha256 { get; }

    private static bool IsHex(string value)
    {
        foreach (char character in value)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}
