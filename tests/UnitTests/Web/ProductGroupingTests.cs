using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Catalog;
using static PenguinPlank.UnitTests.Web.ProductListTestData;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Example tests for grouping products by category (requirement 6.2).</summary>
public sealed class ProductGroupingTests
{
    [Fact]
    public void Group_SeveralCategories_SortsByNameIgnoringCase()
    {
        ProductResponse[] products = [Product("A", "trivets"), Product("B", "Boards"), Product("C", "Coasters")];

        IReadOnlyList<ProductGroup> groups = ProductGrouping.Group(products);

        Assert.Equal(["Boards", "Coasters", "trivets"], groups.Select(group => group.Name));
    }

    [Fact]
    public void Group_BlankAndNullCategory_FormOneUncategorizedGroupLast()
    {
        ProductResponse nullCategory = Product("A");
        ProductResponse blankCategory = Product("B", "   ");
        ProductResponse emptyCategory = Product("C", string.Empty);
        ProductResponse[] products = [nullCategory, Product("D", "Zebra boards"), blankCategory, emptyCategory];

        IReadOnlyList<ProductGroup> groups = ProductGrouping.Group(products);

        Assert.Equal(["Zebra boards", "Uncategorized"], groups.Select(group => group.Name));
        ProductGroup uncategorized = groups[^1];
        Assert.Equal(ProductGrouping.UncategorizedKey, uncategorized.Key);
        Assert.Equal([nullCategory, blankCategory, emptyCategory], uncategorized.Products);
    }

    [Fact]
    public void Group_CategoriesDifferingInCaseAndSpaces_MergeUnderFirstSpelling()
    {
        ProductResponse[] products = [Product("A", " Cutting Boards "), Product("B", "cutting boards"), Product("C", "CUTTING BOARDS")];

        ProductGroup group = Assert.Single(ProductGrouping.Group(products));

        Assert.Equal("Cutting Boards", group.Name);
        Assert.Equal("CUTTING BOARDS", group.Key);
        Assert.Equal(3, group.Products.Count);
    }

    [Fact]
    public void Group_ProductsInOneCategory_KeepInputOrder()
    {
        ProductResponse zulu = Product("Zulu", "Boards");
        ProductResponse alpha = Product("Alpha", "Boards");
        ProductResponse mike = Product("Mike", "Boards");

        IReadOnlyList<ProductGroup> groups = ProductGrouping.Group([zulu, Product("Other", "Coasters"), alpha, mike]);

        Assert.Equal("Boards", groups[0].Name);
        Assert.Equal([zulu, alpha, mike], groups[0].Products);
    }

    [Fact]
    public void Group_NoProducts_ReturnsNoGroups()
    {
        Assert.Empty(ProductGrouping.Group([]));
    }
}
