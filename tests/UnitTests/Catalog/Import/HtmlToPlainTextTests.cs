using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class HtmlToPlainTextTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("plain text", "plain text")]
    public void Convert_EmptyOrPlain_ReturnsTrimmedText(string? html, string expected)
    {
        Assert.Equal(expected, HtmlToPlainText.Convert(html));
    }

    [Fact]
    public void Convert_ParagraphsAndBreaks_BecomeLineBreaks()
    {
        string result = HtmlToPlainText.Convert("<p>One</p><p>Two<br>Three<br/>Four</p><hr>Five");

        Assert.Equal("One\n\nTwo\nThree\nFour\n\nFive", result);
    }

    [Fact]
    public void Convert_Headings_BecomeLineBreaks()
    {
        Assert.Equal("Title\n\nBody", HtmlToPlainText.Convert("<h1>Title</h1><div>Body</div>"));
    }

    [Fact]
    public void Convert_ListItems_ArePrefixed()
    {
        string result = HtmlToPlainText.Convert("<ul><li>Maple</li><li>Walnut</li></ul>");

        Assert.Equal("- Maple\n- Walnut", result);
    }

    [Fact]
    public void Convert_ScriptAndStyle_ContentIsDiscarded()
    {
        string result = HtmlToPlainText.Convert(
            "A<script type=\"x\">alert('<b>')</script>B<STYLE>p{color:red}</STYLE>C");

        Assert.Equal("ABC", result);
    }

    [Fact]
    public void Convert_UnterminatedScript_DiscardsRest()
    {
        Assert.Equal("A", HtmlToPlainText.Convert("A<script>alert(1)"));
    }

    [Fact]
    public void Convert_AttributesIncludingDataAndGreaterThanInQuotes_AreRemoved()
    {
        string result = HtmlToPlainText.Convert(
            "<span data-x=\"a>b\" class='c'>Hi</span><a href=\"http://x\">link</a>");

        Assert.Equal("Hilink", result);
    }

    [Fact]
    public void Convert_UnterminatedTag_IsNotCopied()
    {
        Assert.Equal("A", HtmlToPlainText.Convert("A<img src=\"x"));
    }

    [Fact]
    public void Convert_LessThanThatIsNotATag_IsKeptAsText()
    {
        Assert.Equal("a < b and 1 <2", HtmlToPlainText.Convert("a < b and 1 <2"));
    }

    [Fact]
    public void Convert_Comment_IsRemoved()
    {
        Assert.Equal("AB", HtmlToPlainText.Convert("A<!-- <p>x</p> -->B"));
    }

    [Fact]
    public void Convert_Entities_AreDecodedExactlyOnce()
    {
        string result = HtmlToPlainText.Convert("Tom &amp; Jerry &lt;b&gt; &amp;amp; &quot;q&quot;");

        Assert.Equal("Tom & Jerry <b> &amp; \"q\"", result);
    }

    [Fact]
    public void Convert_NonBreakingSpaces_BecomeSpaces()
    {
        Assert.Equal("a b c", HtmlToPlainText.Convert("a&nbsp;b\u00A0c"));
    }

    [Fact]
    public void Convert_ThreeOrMoreLineBreaks_CollapseToTwo()
    {
        Assert.Equal("a\n\nb", HtmlToPlainText.Convert("a<br><br><br><br>b"));
    }

    [Fact]
    public void Convert_LeadingAndTrailingBlocks_AreTrimmed()
    {
        Assert.Equal("a", HtmlToPlainText.Convert("<p>a</p>"));
    }

    [Fact]
    public void Convert_ParamTag_IsNotTreatedAsParagraph()
    {
        Assert.Equal("ab", HtmlToPlainText.Convert("a<param x=\"1\">b"));
    }
}
