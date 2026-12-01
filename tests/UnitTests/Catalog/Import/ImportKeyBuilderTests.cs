using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class ImportKeyBuilderTests
{
    private static readonly string?[] s_noOptions = [];
    private static readonly string?[] s_largeWalnut = ["Large", " Walnut "];
    private static readonly string?[] s_defaultTitleOnly = ["Default Title"];
    private static readonly string?[] s_pipeJoinedOptions = ["a|b", "c"];
    private static readonly string?[] s_splitOptions = ["a", "b", "c"];

    [Fact]
    public void ProductKey_Handle_IsTrimmedLowercasedAndPrefixed()
    {
        Assert.Equal("p:cherry-keychain", ImportKeyBuilder.ProductKey("  Cherry-Keychain "));
    }

    [Fact]
    public void ProductKey_SpecialCharacters_AreEscaped()
    {
        Assert.Equal("p:a\\|b\\\\c", ImportKeyBuilder.ProductKey("a|b\\c"));
    }

    [Fact]
    public void VariantKey_TwoOptions_PadsThirdPartAsEmpty()
    {
        string key = ImportKeyBuilder.VariantKey("Board", s_largeWalnut);

        Assert.Equal("v:board|large|walnut|", key);
    }

    [Fact]
    public void VariantKey_DefaultTitle_IsKeptAsNormalPart()
    {
        Assert.Equal("v:mug|default title||", ImportKeyBuilder.VariantKey("mug", s_defaultTitleOnly));
    }

    [Fact]
    public void VariantKey_PipeInsideOption_DoesNotCollideWithTwoOptions()
    {
        string joined = ImportKeyBuilder.VariantKey("h", s_pipeJoinedOptions);
        string split = ImportKeyBuilder.VariantKey("h", s_splitOptions);

        Assert.NotEqual(joined, split);
    }

    [Fact]
    public void IdentifierKeys_UseIdPrefixes()
    {
        Assert.Equal("p:id:123", ImportKeyBuilder.ProductIdentifierKey(" 123 "));
        Assert.Equal("v:id:456", ImportKeyBuilder.VariantIdentifierKey("456"));
    }

    [Fact]
    public void ProductKeyAndVariantKey_SameHandle_NeverEqual()
    {
        Assert.NotEqual(ImportKeyBuilder.ProductKey("x"), ImportKeyBuilder.VariantKey("x", s_noOptions));
    }

    [Theory]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public void IsWithinMaxLength_Boundary_ReportsExpected(int length, bool expected)
    {
        Assert.Equal(expected, ImportKeyBuilder.IsWithinMaxLength(new string('k', length)));
    }
}
