using CsCheck;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// CsCheck generators for HTML documents made of paragraphs, headings, line breaks, lists, entities, attributes,
/// script, style, and comments. Each generated <see cref="HtmlFragment"/> carries the model tokens that
/// <see cref="HtmlModelRenderer"/> turns into the expected plain text.
/// </summary>
/// <remarks>
/// Every attribute value, script or style body, and comment contains the marker <c>zz</c>, and no generated word
/// does, so a test can assert that none of that content reaches the output.
/// </remarks>
public static class HtmlTreeGenerator
{
    /// <summary>The marker that appears only in content that must not reach the output.</summary>
    public const string DiscardedMarker = "zz";

    private const int MaxDepth = 2;

    private static readonly string[] s_words =
        ["maple", "walnut", "board", "Tom", "oak", "x1", "hand", "made", "cherry", "42", "Caf\u00E9", "sold!"];

    // Source entity and the text it decodes to when decoded exactly once.
    private static readonly (string Source, string Expected)[] s_entities =
    [
        ("&amp;", "&"),
        ("&lt;", "<"),
        ("&gt;", ">"),
        ("&quot;", "\""),
        ("&#39;", "'"),
        ("&#169;", "\u00A9"),
        ("&nbsp;", "\u00A0"),
        ("\u00A0", "\u00A0"),
        ("&amp;lt;", "&lt;"),
        ("&amp;amp;", "&amp;"),
        ("&amp;nbsp;", "&nbsp;"),
        ("&amp;#39;", "&#39;"),
    ];

    private static readonly string[] s_attributes =
    [
        " class=\"zz-class\"",
        " data-note='zz \"quoted\"'",
        " title=\"a>b zz-title\"",
        " href=\"http://zz.example/?a=1&amp;b=2\"",
        " data-flag",
        " id=zz1",
        " style=\"color:red\" data-zz=\"1\"",
    ];

    private static readonly string[] s_inlineTags = ["span", "b", "i", "em", "strong", "a", "small", "code"];

    private static readonly string[] s_blockTags = ["p", "div", "h1", "h2", "h3", "h4", "h5", "h6"];

    private static readonly string[] s_scriptBodies =
    [
        "alert('<b>zz</b>');",
        "var a = 1 < 2 && b > 3; // zz",
        "p{color:red} /* zz */",
        "document.write(\"</p><li>zz\")",
        "&amp; zz &lt;",
    ];

    /// <summary>Gets a generator of whole documents: zero to six top-level constructs.</summary>
    /// <returns>The generator.</returns>
    public static Gen<HtmlFragment> Document()
    {
        return Flow(MaxDepth).Array[0, 6].Select(HtmlFragment.Concat);
    }

    private static Gen<HtmlFragment> Flow(int depth)
    {
        Gen<HtmlFragment> inline = Inline(1);
        return depth <= 0
            ? inline
            : Gen.OneOf(inline, Block(depth), List());
    }

    private static Gen<HtmlFragment> Inline(int depth)
    {
        Gen<HtmlFragment> leaf = Gen.OneOf(Text(), VoidBreak(), Discarded(), Comment());
        if (depth <= 0)
        {
            return leaf;
        }

        Gen<HtmlFragment> wrapper = Gen.Select(CasedTag(s_inlineTags), Attributes(), Inline(depth - 1).Array[0, 3])
            .Select(parts => Wrap(parts.Item1, parts.Item2, parts.Item3, [], []));
        return Gen.OneOf(leaf, wrapper);
    }

    private static Gen<HtmlFragment> Block(int depth)
    {
        return Gen.Select(CasedTag(s_blockTags), Attributes(), Flow(depth - 1).Array[0, 3])
            .Select(parts => Wrap(
                parts.Item1,
                parts.Item2,
                parts.Item3,
                [HtmlToken.ForLineBreak()],
                [HtmlToken.ForLineBreak()]));
    }

    private static Gen<HtmlFragment> List()
    {
        Gen<HtmlFragment> item = Gen.Select(CasedTag(["li"]), Attributes(), Inline(1).Array[0, 3], Gen.Bool)
            .Select(parts =>
            {
                (string tag, string attributes, HtmlFragment[] children, bool isClosed) = parts;
                HtmlFragment body = HtmlFragment.Concat(children);
                var tokens = new List<HtmlToken> { new(HtmlTokenKind.ListItemStart, string.Empty) };
                tokens.AddRange(body.Tokens);
                if (isClosed)
                {
                    tokens.Add(new HtmlToken(HtmlTokenKind.ListItemEnd, string.Empty));
                }

                string close = isClosed ? $"</{tag}>" : string.Empty;
                return new HtmlFragment($"<{tag}{attributes}>{body.Source}{close}", tokens);
            });

        return Gen.Select(CasedTag(["ul", "ol"]), Attributes(), item.Array[1, 3])
            .Select(parts => Wrap(
                parts.Item1,
                parts.Item2,
                parts.Item3,
                [HtmlToken.ForLineBreak()],
                [HtmlToken.ForLineBreak()]));
    }

    private static Gen<HtmlFragment> Text()
    {
        Gen<(string Source, string Expected)> part = Gen.OneOf(
            Gen.OneOfConst(s_words).Select(word => (word, word)),
            Gen.OneOfConst(s_entities));

        return Gen.Select(part, Gen.Bool).Array[1, 4].Select(parts =>
        {
            var source = new System.Text.StringBuilder();
            var expected = new System.Text.StringBuilder();
            foreach (((string partSource, string partExpected), bool hasSpace) in parts)
            {
                source.Append(partSource);
                expected.Append(partExpected);
                if (hasSpace)
                {
                    source.Append(' ');
                    expected.Append(' ');
                }
            }

            return new HtmlFragment(source.ToString(), [HtmlToken.ForText(expected.ToString())]);
        });
    }

    private static Gen<HtmlFragment> VoidBreak()
    {
        return Gen.Select(CasedTag(["br", "hr"]), Attributes(), Gen.OneOfConst("", "/", " /"))
            .Select(parts => new HtmlFragment($"<{parts.Item1}{parts.Item2}{parts.Item3}>", [HtmlToken.ForLineBreak()]));
    }

    private static Gen<HtmlFragment> Discarded()
    {
        return Gen.Select(CasedTag(["script", "style"]), Attributes(), Gen.OneOfConst(s_scriptBodies), Gen.Bool)
            .Select(parts =>
            {
                (string tag, string attributes, string body, bool upperClose) = parts;
                string close = upperClose ? tag.ToUpperInvariant() : tag.ToLowerInvariant();
                return new HtmlFragment($"<{tag}{attributes}>{body}</{close}>", []);
            });
    }

    private static Gen<HtmlFragment> Comment()
    {
        return Gen.OneOfConst("<!-- zz -->", "<!-- zz <p>hidden</p> -->", "<!---->")
            .Select(comment => new HtmlFragment(comment, []));
    }

    private static HtmlFragment Wrap(
        string tag,
        string attributes,
        IReadOnlyList<HtmlFragment> children,
        IReadOnlyList<HtmlToken> before,
        IReadOnlyList<HtmlToken> after)
    {
        HtmlFragment body = HtmlFragment.Concat(children);
        return new HtmlFragment(
            $"<{tag}{attributes}>{body.Source}</{tag}>",
            before.Concat(body.Tokens).Concat(after).ToArray());
    }

    private static Gen<string> CasedTag(string[] tags)
    {
        return Gen.Select(Gen.OneOfConst(tags), Gen.Bool)
            .Select(parts => parts.Item2 ? parts.Item1.ToUpperInvariant() : parts.Item1);
    }

    private static Gen<string> Attributes()
    {
        return Gen.OneOfConst(s_attributes).Array[0, 3].Select(attributes => string.Concat(attributes));
    }
}
