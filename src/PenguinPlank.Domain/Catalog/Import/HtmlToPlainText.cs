using System.Collections.Frozen;
using System.Net;
using System.Text;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Converts a Shopify "Body (HTML)" value to plain text (catalog-csv-import requirements 4.2, 4.3).
/// </summary>
/// <remarks>
/// <para>
/// The conversion is a pure function of its input. It discards <c>script</c> and <c>style</c>
/// content, turns the boundaries of <c>p</c>, <c>div</c>, <c>h1</c> to <c>h6</c>, <c>br</c>,
/// <c>hr</c>, <c>ul</c>, and <c>ol</c> into line breaks, prefixes each <c>li</c> with
/// <c>"- "</c>, and removes every other tag together with its attributes (including
/// <c>data-*</c>). Character entities are decoded exactly once, after tags are removed, so the
/// decoded text is never parsed again. Non-breaking spaces become spaces, runs of three or more
/// line breaks become two, and the result is trimmed.
/// </para>
/// <para>
/// A <c>&lt;</c> that does not start a tag (for example <c>"a &lt; b"</c>) is ordinary text. An
/// unterminated tag, comment, or script/style element discards the rest of the input, so a
/// partial tag is never copied into the output. Text that was entity-encoded in the input
/// (for example <c>&amp;lt;b&amp;gt;</c>) decodes to literal characters; the Browser_Client
/// renders all text encoded.
/// </para>
/// </remarks>
public static class HtmlToPlainText
{
    private const char LineBreak = '\n';
    private const string ListItemPrefix = "- ";
    private const string CommentStart = "<!--";
    private const string CommentEnd = "-->";

    private static readonly FrozenSet<string> s_lineBreakTags = new[]
    {
        "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "br", "hr", "ul", "ol",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> s_discardedContentTags = new[]
    {
        "script", "style",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Converts an HTML fragment to plain text.
    /// </summary>
    /// <param name="html">The HTML value; <see langword="null"/> or empty yields an empty string.</param>
    /// <returns>Trimmed plain text containing no tags from the input.</returns>
    public static string Convert(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        var output = new StringBuilder(html.Length);
        int position = 0;

        while (position < html.Length)
        {
            int tagStart = FindTagStart(html, position);
            if (tagStart < 0)
            {
                AppendText(output, html, position, html.Length);
                break;
            }

            AppendText(output, html, position, tagStart);

            if (string.CompareOrdinal(html, tagStart, CommentStart, 0, CommentStart.Length) == 0)
            {
                int commentEnd = html.IndexOf(CommentEnd, tagStart + CommentStart.Length, StringComparison.Ordinal);
                if (commentEnd < 0)
                {
                    break;
                }

                position = commentEnd + CommentEnd.Length;
                continue;
            }

            int tagEnd = FindTagEnd(html, tagStart);
            if (tagEnd < 0)
            {
                break;
            }

            ReadTagName(html, tagStart, out string name, out bool isClosing);
            position = tagEnd + 1;

            if (!isClosing && s_discardedContentTags.Contains(name))
            {
                position = FindClosingTagEnd(html, position, name);
                if (position < 0)
                {
                    break;
                }
            }
            else if (name.Equals("li", StringComparison.OrdinalIgnoreCase))
            {
                if (output.Length > 0 && output[^1] != LineBreak)
                {
                    output.Append(LineBreak);
                }

                if (!isClosing)
                {
                    output.Append(ListItemPrefix);
                }
            }
            else if (s_lineBreakTags.Contains(name))
            {
                output.Append(LineBreak);
            }
        }

        return Finish(output.ToString());
    }

    private static void AppendText(StringBuilder output, string html, int start, int end)
    {
        if (end > start)
        {
            output.Append(WebUtility.HtmlDecode(html.Substring(start, end - start)));
        }
    }

    private static string Finish(string text)
    {
        string normalized = text
            .Replace('\u00A0', ' ')
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', LineBreak);

        var collapsed = new StringBuilder(normalized.Length);
        int consecutiveBreaks = 0;
        foreach (char character in normalized)
        {
            consecutiveBreaks = character == LineBreak ? consecutiveBreaks + 1 : 0;
            if (consecutiveBreaks <= 2)
            {
                collapsed.Append(character);
            }
        }

        return collapsed.ToString().Trim();
    }

    /// <summary>Finds the next '&lt;' that begins a tag, closing tag, or comment; -1 when none.</summary>
    private static int FindTagStart(string html, int from)
    {
        int index = from;
        while (index < html.Length)
        {
            index = html.IndexOf('<', index);
            if (index < 0 || index + 1 >= html.Length)
            {
                return -1;
            }

            char next = html[index + 1];
            bool startsTag = char.IsAsciiLetter(next)
                || (next == '/' && index + 2 < html.Length && char.IsAsciiLetter(html[index + 2]))
                || string.CompareOrdinal(html, index, CommentStart, 0, CommentStart.Length) == 0;
            if (startsTag)
            {
                return index;
            }

            index++;
        }

        return -1;
    }

    /// <summary>Finds the '&gt;' that ends the tag at <paramref name="tagStart"/>, skipping quoted attribute values.</summary>
    private static int FindTagEnd(string html, int tagStart)
    {
        char quote = '\0';
        for (int index = tagStart + 1; index < html.Length; index++)
        {
            char character = html[index];
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }
            }
            else if (character is '"' or '\'')
            {
                quote = character;
            }
            else if (character == '>')
            {
                return index;
            }
        }

        return -1;
    }

    private static void ReadTagName(string html, int tagStart, out string name, out bool isClosing)
    {
        int index = tagStart + 1;
        isClosing = html[index] == '/';
        if (isClosing)
        {
            index++;
        }

        int nameStart = index;
        while (index < html.Length && char.IsAsciiLetterOrDigit(html[index]))
        {
            index++;
        }

        name = html.Substring(nameStart, index - nameStart);
    }

    /// <summary>Returns the index after the end of the next closing tag named <paramref name="name"/>, or -1.</summary>
    private static int FindClosingTagEnd(string html, int from, string name)
    {
        string closing = "</" + name;
        int index = from;
        while (index < html.Length)
        {
            index = html.IndexOf(closing, index, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return -1;
            }

            int afterName = index + closing.Length;
            if (afterName >= html.Length || !char.IsAsciiLetterOrDigit(html[afterName]))
            {
                int end = html.IndexOf('>', afterName);
                return end < 0 ? -1 : end + 1;
            }

            index = afterName;
        }

        return -1;
    }
}
