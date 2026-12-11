using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Catalog;
using static PenguinPlank.UnitTests.Web.ProductListTestData;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Example tests for the Category filter options (requirement 5.3).</summary>
public sealed class ProductCategoryOptionsTests
{
    [Fact]
    public void From_MixedCaseAndSpaces_ReturnsDistinctTrimmedSortedCategories()
    {
        ProductResponse[] products =
        [
            Product("A", "trivets"),
            Product("B", " Boards "),
            Product("C", "boards"),
            Product("D", "Coasters"),
        ];

        Assert.Equal(["Boards", "Coasters", "trivets"], ProductCategoryOptions.From(products));
    }

    [Fact]
    public void From_BlankOrMissingCategory_AddsUncategorizedLast()
    {
        ProductResponse[] products = [Product("A"), Product("B", "Zebra boards"), Product("C", "  ")];

        Assert.Equal(["Zebra boards", ProductCategoryOptions.Uncategorized], ProductCategoryOptions.From(products));
    }

    [Fact]
    public void From_EveryProductCategorized_OmitsUncategorized()
    {
        Assert.Equal(["Boards"], ProductCategoryOptions.From([Product("A", "Boards")]));
    }

    [Fact]
    public void From_NoProducts_ReturnsNoOptions()
    {
        Assert.Empty(ProductCategoryOptions.From([]));
    }
}
