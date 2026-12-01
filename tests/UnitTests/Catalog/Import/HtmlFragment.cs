namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>The kinds of output a generated HTML construct contributes to the model-rendered plain text.</summary>
public enum HtmlTokenKind
{
    /// <summary>Literal decoded text.</summary>
    Text,

    /// <summary>A block boundary: one line break.</summary>
    LineBreak,

    /// <summary>The start of a list item: a line start followed by the "- " prefix.</summary>
    ListItemStart,

    /// <summary>The end of a list item: a line break unless the output is already at a line start.</summary>
    ListItemEnd,
}

/// <summary>One step of the expected output of a generated HTML construct.</summary>
/// <param name="Kind">What the step contributes.</param>
/// <param name="Text">The decoded text, for <see cref="HtmlTokenKind.Text"/> only.</param>
public readonly record struct HtmlToken(HtmlTokenKind Kind, string Text)
{
    /// <summary>Gets a token that appends decoded text.</summary>
    /// <param name="text">The decoded text.</param>
    /// <returns>The token.</returns>
    public static HtmlToken ForText(string text)
    {
        return new HtmlToken(HtmlTokenKind.Text, text);
    }

    /// <summary>Gets a token for a block boundary.</summary>
    public static HtmlToken ForLineBreak()
    {
        return new HtmlToken(HtmlTokenKind.LineBreak, string.Empty);
    }
}

/// <summary>
/// A generated piece of HTML together with the model tokens that describe the plain text it must convert to.
/// </summary>
/// <param name="Source">The HTML text, including every tag, attribute, entity, script, and style block.</param>
/// <param name="Tokens">The expected output steps, in order.</param>
public sealed record HtmlFragment(string Source, IReadOnlyList<HtmlToken> Tokens)
{
    /// <summary>Joins fragments in order.</summary>
    /// <param name="fragments">The fragments to join.</param>
    /// <returns>One fragment whose source and tokens are the concatenation of the inputs.</returns>
    public static HtmlFragment Concat(IEnumerable<HtmlFragment> fragments)
    {
        ArgumentNullException.ThrowIfNull(fragments);

        HtmlFragment[] materialized = fragments.ToArray();
        return new HtmlFragment(
            string.Concat(materialized.Select(fragment => fragment.Source)),
            materialized.SelectMany(fragment => fragment.Tokens).ToArray());
    }
}
