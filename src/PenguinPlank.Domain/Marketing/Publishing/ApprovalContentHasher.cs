using System.Security.Cryptography;
using System.Text;

namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Computes the deterministic SHA-256 content hash of an <see cref="ApprovalContent"/>. Pure.
/// </summary>
/// <remarks>
/// The encoding is canonical: a version tag, then every field in a fixed order. Strings and byte runs carry a
/// 4-byte little-endian length prefix, so no two field layouts can produce the same bytes. Numbers are
/// little-endian, instants are UTC ticks, enums are their pinned numeric values and optional values carry a
/// presence byte. Nothing depends on the current culture. The acknowledged codes are sorted and de-duplicated.
/// </remarks>
public static class ApprovalContentHasher
{
    private const string FormatTag = "PenguinPlank.ApprovalContent.v1";

    // Strict: text with a lone surrogate throws instead of silently becoming U+FFFD and colliding with real U+FFFD text.
    // ApprovalContent rejects such text up front, so this is a second line of defence.
    private static readonly UTF8Encoding s_strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Hashes the content.</summary>
    /// <param name="content">The content.</param>
    /// <returns>The SHA-256 as 64 lower-case hexadecimal characters.</returns>
    public static string Hash(ApprovalContent content)
    {
        ArgumentNullException.ThrowIfNull(content);

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, s_strictUtf8, leaveOpen: true))
        {
            WriteString(writer, FormatTag);
            writer.Write((int)content.Platform);
            WriteString(writer, content.Caption);
            WriteBytes(writer, content.PreparedImage.Id.ToByteArray());
            WriteString(writer, content.PreparedImage.Sha256);
            writer.Write(content.PlannedAtUtc.UtcTicks);
            writer.Write((int)content.SourceType);
            WriteBytes(writer, content.SourceId.ToByteArray());
            WriteOptionalInt(writer, content.PostIntent is PostIntent intent ? (int)intent : null);

            SocialWarningCode[] codes = [.. content.AcknowledgedWarningCodes.Distinct().Order()];
            writer.Write(codes.Length);
            foreach (SocialWarningCode code in codes)
            {
                writer.Write((int)code);
            }

            WriteOptionalInt(writer, content.Remediation.Kind is ImageRemediationKind kind ? (int)kind : null);
            WriteString(writer, content.Remediation.Parameters);
            writer.Write(content.Remediation.ConfirmedAtUtc.UtcTicks);
        }

        return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }

    private static void WriteString(BinaryWriter writer, string value) => WriteBytes(writer, s_strictUtf8.GetBytes(value));

    private static void WriteBytes(BinaryWriter writer, byte[] value)
    {
        writer.Write(value.Length);
        writer.Write(value);
    }

    private static void WriteOptionalInt(BinaryWriter writer, int? value)
    {
        writer.Write(value.HasValue);
        writer.Write(value.GetValueOrDefault());
    }
}
