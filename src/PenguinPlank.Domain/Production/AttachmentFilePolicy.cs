using System.Text;
using PenguinPlank.Domain.Common;
namespace PenguinPlank.Domain.Production;

/// <summary>How an accepted attachment file is stored and served.</summary>
/// <param name="Extension">The lower-case extension, with its dot.</param>
/// <param name="ContentType">The content type it is served with.</param>
/// <param name="CanViewInline">Whether a browser may show it in place: PDF, PNG, JPEG, plain text and Markdown (as plain text).</param>
public sealed record AttachmentFileType(string Extension, string ContentType, bool CanViewInline);

/// <summary>
/// Decides whether an uploaded file is accepted: its extension must be allowed for its kind, its first bytes must look like
/// that format, it must not be an executable or a web page, and it must fit the size limit. Toolpath files (.nc, .gcode,
/// .tap, .ngc) are not accepted. Nothing is shown in place unless it is PDF, PNG, JPEG or text; SVG, which can carry
/// script, is download only.
/// </summary>
public static class AttachmentFilePolicy
{
    /// <summary>The number of leading bytes the policy needs.</summary>
    public const int ProbeLength = 512;

    /// <summary>The default size limit, 25 MB.</summary>
    public const long DefaultMaximumBytes = 25L * 1024 * 1024;

    private const string OctetStream = "application/octet-stream";

    private static readonly Dictionary<string, AttachmentFileType> s_design = new(StringComparer.OrdinalIgnoreCase)
    {
        [".c2d"] = new(".c2d", OctetStream, false),
        [".svg"] = new(".svg", "image/svg+xml", false),
        [".dxf"] = new(".dxf", "image/vnd.dxf", false),
        [".dwg"] = new(".dwg", "image/vnd.dwg", false),
        [".eps"] = new(".eps", "application/postscript", false),
        [".ai"] = new(".ai", "application/postscript", false),
        [".pdf"] = new(".pdf", "application/pdf", true),
        [".crv"] = new(".crv", OctetStream, false),
        [".crv3d"] = new(".crv3d", OctetStream, false),
    };

    private static readonly Dictionary<string, AttachmentFileType> s_sop = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = new(".pdf", "application/pdf", true),
        [".docx"] = new(".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", false),
        [".txt"] = new(".txt", "text/plain; charset=utf-8", true),
        [".md"] = new(".md", "text/plain; charset=utf-8", true),
        [".png"] = new(".png", "image/png", true),
        [".jpg"] = new(".jpg", "image/jpeg", true),
        [".jpeg"] = new(".jpeg", "image/jpeg", true),
    };

    /// <summary>Says a file is over the limit, for example "The file is larger than the 25 MB limit."</summary>
    /// <param name="maximumBytes">The limit.</param>
    /// <returns>The message.</returns>
    public static string TooLargeMessage(long maximumBytes) =>
        "The file is larger than the " + (maximumBytes >= 1024 * 1024 ? $"{maximumBytes / (1024 * 1024)} MB" : $"{Math.Max(1, maximumBytes / 1024)} KB") + " limit.";

    /// <summary>Gets the extensions accepted for a kind, for help text and the file picker.</summary>
    /// <param name="kind">The attachment kind.</param>
    /// <returns>The extensions, with their dots.</returns>
    public static IReadOnlyList<string> AllowedExtensions(AttachmentKind kind) => [.. Types(kind).Keys];

    /// <summary>Validates an upload.</summary>
    /// <param name="kind">Design file or SOP.</param>
    /// <param name="fileName">The normalized file name.</param>
    /// <param name="sizeBytes">The file size.</param>
    /// <param name="probe">The first bytes, up to <see cref="ProbeLength"/>.</param>
    /// <param name="maximumBytes">The size limit.</param>
    /// <returns>How to store and serve the file; a <see cref="ErrorCode.Validation"/> failure for a wrong or empty file, or an <see cref="ErrorCode.UploadRejected"/> failure for one over the limit.</returns>
    public static Result<AttachmentFileType> Validate(AttachmentKind kind, string fileName, long sizeBytes, ReadOnlySpan<byte> probe, long maximumBytes)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        string extension = Path.GetExtension(fileName);
        if (!Types(kind).TryGetValue(extension, out AttachmentFileType? type))
        {
            return Reject($"{(extension.Length == 0 ? "Files without an extension" : extension + " files")} cannot be attached as "
                + $"{(kind == AttachmentKind.Design ? "a CNC design" : "an SOP")}. Use {string.Join(", ", AllowedExtensions(kind))}.");
        }

        if (sizeBytes <= 0 || probe.IsEmpty)
        {
            return Reject("The file is empty.");
        }

        if (sizeBytes > maximumBytes)
        {
            return Result.Failure<AttachmentFileType>(ErrorCode.UploadRejected, TooLargeMessage(maximumBytes));
        }

        if (LooksExecutableOrWebPage(probe, extension))
        {
            return Reject("The file looks like a program or a web page, not a " + extension + " file.");
        }

        return MatchesFormat(extension.ToLowerInvariant(), probe)
            ? Result.Success(type)
            : Reject($"The file's content does not look like a {extension} file. Check that it was saved in that format.");
    }

    private static Dictionary<string, AttachmentFileType> Types(AttachmentKind kind) => kind == AttachmentKind.Design ? s_design : s_sop;

    // A wrong format is a validation failure; only a file over the limit is "too large".
    private static Result<AttachmentFileType> Reject(string message) => Result.Failure<AttachmentFileType>(ErrorCode.Validation, message);

    private static bool MatchesFormat(string extension, ReadOnlySpan<byte> probe) => extension switch
    {
        ".pdf" => StartsWith(probe, "%PDF-"),
        ".png" => probe.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        ".jpg" or ".jpeg" => probe.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]),
        ".docx" => probe.StartsWith((ReadOnlySpan<byte>)[0x50, 0x4B, 0x03, 0x04]),
        ".txt" or ".md" => IsText(probe),

        // Carbide Create saves .c2d as an SQLite database; older versions saved JSON text.
        ".c2d" => StartsWith(probe, "SQLite format 3\0") || (IsText(probe) && FirstNonSpace(probe) is (byte)'{' or (byte)'['),
        ".svg" => IsText(probe) && Encoding.UTF8.GetString(probe).Contains("<svg", StringComparison.OrdinalIgnoreCase),
        ".dxf" => StartsWith(probe, "AutoCAD Binary DXF") || IsText(probe),
        ".dwg" => StartsWith(probe, "AC10") || StartsWith(probe, "AC1."),
        ".eps" => StartsWith(probe, "%!PS") || probe.StartsWith((ReadOnlySpan<byte>)[0xC5, 0xD0, 0xD3, 0xC6]),

        // Illustrator files are PDF-compatible, or PostScript for older versions.
        ".ai" => StartsWith(probe, "%PDF-") || StartsWith(probe, "%!PS"),

        // Vectric files have no published signature; they are checked only for executable or web page content.
        ".crv" or ".crv3d" => true,
        _ => false,
    };

    private static bool LooksExecutableOrWebPage(ReadOnlySpan<byte> probe, string extension)
    {
        if (StartsWith(probe, "MZ") || probe.StartsWith((ReadOnlySpan<byte>)[0x7F, 0x45, 0x4C, 0x46]) || StartsWith(probe, "#!"))
        {
            return true;
        }

        if (!IsText(probe) || string.Equals(extension, ".svg", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string head = Encoding.UTF8.GetString(probe).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        return head.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase)
            || head.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
            || head.StartsWith("<script", StringComparison.OrdinalIgnoreCase);
    }

    private static bool StartsWith(ReadOnlySpan<byte> probe, string ascii) => probe.StartsWith(Encoding.ASCII.GetBytes(ascii));

    private static byte FirstNonSpace(ReadOnlySpan<byte> probe)
    {
        foreach (byte value in probe)
        {
            if (value is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0xEF or 0xBB or 0xBF))
            {
                return value;
            }
        }

        return 0;
    }

    // Text is UTF-8 without NUL bytes. The probe may end inside a multi-byte character, which is allowed.
    private static bool IsText(ReadOnlySpan<byte> probe)
    {
        if (probe.Contains((byte)0))
        {
            return false;
        }

        int end = probe.Length;
        for (int back = 1; back <= Math.Min(3, probe.Length); back++)
        {
            byte value = probe[probe.Length - back];
            if ((value & 0xC0) == 0xC0)
            {
                end = probe.Length - back;
                break;
            }

            if ((value & 0x80) == 0)
            {
                break;
            }
        }

        try
        {
            _ = new UTF8Encoding(false, true).GetCharCount(probe[..end]);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
