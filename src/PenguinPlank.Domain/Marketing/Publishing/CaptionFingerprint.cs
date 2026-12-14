using System.Security.Cryptography;
using System.Text;

namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Computes the caption fingerprint used to recognise a post during reconciliation. Line endings are normalised and
/// leading and trailing whitespace is ignored, because a platform may change them; everything else is compared exactly.
/// </summary>
public static class CaptionFingerprint
{
    /// <summary>Computes the fingerprint of a caption.</summary>
    /// <param name="caption">The caption text.</param>
    /// <returns>A lower-case hexadecimal SHA-256 of the normalised caption.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="caption"/> is <see langword="null"/>.</exception>
    public static string Compute(string caption)
    {
        ArgumentNullException.ThrowIfNull(caption);
        string normalized = caption.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }
}
