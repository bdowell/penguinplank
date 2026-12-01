using System.Text;
using System.Text.RegularExpressions;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// The test oracle for <c>HtmlToPlainText</c>: renders model tokens to the expected plain text using the rules in
/// requirement 4.2 and none of the production code.
/// </summary>
public static partial class HtmlModelRenderer
{
    private const char LineBreak = '\n';

    /// <summary>Renders the expected plain text for a token sequence.</summary>
    /// <param name="tokens">The model tokens of a generated document.</param>
    /// <returns>The trimmed text with non-breaking spaces replaced and long line-break runs collapsed.</returns>
    public static string Render(IEnumerable<HtmlToken> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        var output = new StringBuilder();
        foreach (HtmlToken token in tokens)
        {
            switch (token.Kind)
            {
                case HtmlTokenKind.Text:
                    output.Append(token.Text);
                    break;
                case HtmlTokenKind.LineBreak:
                    output.Append(LineBreak);
                    break;
                case HtmlTokenKind.ListItemStart:
                    EnsureLineStart(output);
                    output.Append("- ");
                    break;
                case HtmlTokenKind.ListItemEnd:
                    EnsureLineStart(output);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(tokens), token.Kind, "Unknown token kind.");
            }
        }

        string spaced = output.ToString().Replace('\u00A0', ' ');
        return ThreeOrMoreLineBreaks().Replace(spaced, "\n\n").Trim();
    }

    private static void EnsureLineStart(StringBuilder output)
    {
        if (output.Length > 0 && output[^1] != LineBreak)
        {
            output.Append(LineBreak);
        }
    }

    [GeneratedRegex("\n{3,}")]
    private static partial Regex ThreeOrMoreLineBreaks();
}
