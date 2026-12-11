using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Catalog;
using static PenguinPlank.UnitTests.Web.ProductListTestData;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Example tests for the Products page filter and its summary text (requirements 5.4, 5.6 and 6.2).</summary>
public sealed class ProductListFilterTests
{
    [Theory]
    [InlineData(null, null, false, false)]
    [InlineData("  ", "", false, false)]
    [InlineData("oak", null, false, true)]
    [InlineData(null, "Boards", false, true)]
    [InlineData(null, null, true, true)]
    public void IsActive_SearchCategoryOrArchived_IsTrueWhenAnyIsSet(string? search, string? category, bool includeArchived, bool expected)
    {
        ProductListFilter filter = new(search, category, includeArchived);

        Assert.Equal(expected, filter.IsActive);
    }

    [Fact]
    public void ToQuery_NamedCategory_UsesTheServerCategoryFilter()
    {
        ProductListFilter filter = new("oak", "Boards", IncludeArchived: true);

        ProductListQuery query = filter.ToQuery(new PagingOptions(2, 20));

        Assert.Equal("oak", query.Search);
        Assert.Equal("Boards", query.Category);
        Assert.True(query.IncludeArchived);
        Assert.Equal(2, query.Paging.Page);
    }

    [Fact]
    public void ToQueryAndApply_Uncategorized_ReadsWithoutCategoryAndKeepsBlankCategoriesOnly()
    {
        ProductListFilter filter = new(" ", ProductCategoryOptions.Uncategorized, IncludeArchived: false);
        ProductResponse none = Product("A");
        ProductResponse blank = Product("B", "  ");
        ProductResponse named = Product("C", "Boards");

        ProductListQuery query = filter.ToQuery(new PagingOptions(1, 200));
        IReadOnlyList<ProductResponse> kept = filter.Apply([none, named, blank]);

        Assert.True(filter.IsUncategorized);
        Assert.Null(query.Category);
        Assert.Null(query.Search);
        Assert.Equal([none, blank], kept);
    }

    [Theory]
    [InlineData(2L, 3L, "Showing 2 of 3 products")]
    [InlineData(1L, 1L, "Showing 1 of 1 product")]
    [InlineData(1L, null, "Showing 1 product")]
    [InlineData(0L, null, "Showing 0 products")]
    public void Summary_ShownAndTotal_FormatsTheText(long shown, long? total, string expected) =>
        Assert.Equal(expected, ProductListText.Summary(shown, total));

    [Theory]
    [InlineData(1, "Boards \u00B7 1 product")]
    [InlineData(3, "Boards \u00B7 3 products")]
    public void GroupHeader_Count_UsesSingularForOne(int count, string expected) =>
        Assert.Equal(expected, ProductListText.GroupHeader("Boards", count));
}
