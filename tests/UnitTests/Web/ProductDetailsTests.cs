using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Catalog;
using PenguinPlank.Web.Operations;
using static PenguinPlank.UnitTests.Web.ProductListTestData;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Example tests for the per-product variant summary and wood pills (requirements 3.1 and 4.1 to 4.3).</summary>
public sealed class ProductDetailsTests
{
    private static readonly Guid s_cherry = Guid.Parse("00000000-0000-0000-0000-000000000021");
    private static readonly Guid s_walnut = Guid.Parse("00000000-0000-0000-0000-000000000022");
    private static readonly Guid s_maple = Guid.Parse("00000000-0000-0000-0000-000000000023");
    private static readonly Guid s_hickory = Guid.Parse("00000000-0000-0000-0000-000000000024");

    private static readonly Dictionary<Guid, WoodSpeciesName> s_species = new()
    {
        [s_cherry] = new WoodSpeciesName(s_cherry, "Cherry", false),
        [s_walnut] = new WoodSpeciesName(s_walnut, "Walnut", false),
        [s_maple] = new WoodSpeciesName(s_maple, "Maple", false),
        [s_hickory] = new WoodSpeciesName(s_hickory, "Hickory", false),
    };

    private static readonly Guid s_productId = Guid.NewGuid();

    private static WoodComponentContract[] Wood(params Guid[] speciesIds) =>
        speciesIds.Select(id => new WoodComponentContract { WoodSpeciesId = id }).ToArray();

    private static List<string> WoodNames(ProductDetail detail) =>
        detail.Wood.Visible.Select(badge => badge.Name).ToList();

    [Fact]
    public void Build_ArchivedVariantsExcluded_CountsActiveOnly()
    {
        VariantResponse[] variants =
        [
            Variant(s_productId, 45m),
            Variant(s_productId, 85m),
            Variant(s_productId, 120m, isActive: false),
        ];

        ProductDetail detail = ProductDetails.Build(variants, s_species, includeArchived: false)[s_productId];

        Assert.Equal("2 variants · $45–$85", detail.VariantSummary);
    }

    [Fact]
    public void Build_IncludeArchived_CountsAllVariants()
    {
        VariantResponse[] variants =
        [
            Variant(s_productId, 45m),
            Variant(s_productId, 85m),
            Variant(s_productId, 120m, isActive: false),
        ];

        ProductDetail detail = ProductDetails.Build(variants, s_species, includeArchived: true)[s_productId];

        Assert.Equal("3 variants · $45–$120", detail.VariantSummary);
    }

    [Fact]
    public void Build_OnlyArchivedVariants_ShowsNoVariantsAndNoWood()
    {
        VariantResponse[] variants = [Variant(s_productId, 45m, isActive: false, wood: Wood(s_cherry))];

        ProductDetail detail = ProductDetails.Build(variants, s_species, includeArchived: false)[s_productId];

        Assert.Equal("No variants", detail.VariantSummary);
        Assert.Empty(detail.Wood.Visible);
    }

    [Fact]
    public void Build_ProductWithoutVariants_IsAbsentFromResult()
    {
        IReadOnlyDictionary<Guid, ProductDetail> details =
            ProductDetails.Build([Variant(s_productId, 45m)], s_species, includeArchived: false);

        Assert.False(details.ContainsKey(Guid.NewGuid()));
        Assert.Equal("No variants", ProductDetails.NoVariants.VariantSummary);
        Assert.Empty(ProductDetails.NoVariants.Wood.Visible);
    }

    [Fact]
    public void Build_WoodFromComposition_UnionsDistinctSpecies()
    {
        VariantResponse[] variants =
        [
            Variant(s_productId, wood: Wood(s_cherry)),
            Variant(s_productId, wood: Wood(s_cherry, s_walnut)),
        ];

        ProductDetail detail = ProductDetails.Build(variants, s_species, includeArchived: false)[s_productId];

        Assert.Equal(["Cherry", "Walnut"], WoodNames(detail));
        Assert.Equal(0, detail.Wood.OverflowCount);
    }

    [Fact]
    public void Build_WoodFromNameFallback_MergesWithCompositionIgnoringCase()
    {
        VariantResponse[] variants =
        [
            Variant(s_productId, name: "Small / maple"),
            Variant(s_productId, wood: Wood(s_maple)),
            Variant(s_productId, name: "Large / Walnut"),
        ];

        ProductDetail detail = ProductDetails.Build(variants, s_species, includeArchived: false)[s_productId];

        Assert.Equal(["Maple", "Walnut"], WoodNames(detail));
    }

    [Fact]
    public void Build_WoodsUsedByMoreVariants_ComeFirstThenByName()
    {
        VariantResponse[] variants =
        [
            Variant(s_productId, wood: Wood(s_walnut)),
            Variant(s_productId, wood: Wood(s_maple, s_walnut)),
            Variant(s_productId, wood: Wood(s_cherry, s_walnut)),
        ];

        ProductDetail detail = ProductDetails.Build(variants, s_species, includeArchived: false)[s_productId];

        Assert.Equal(["Walnut", "Cherry", "Maple"], WoodNames(detail));
    }

    [Fact]
    public void Build_FourWoods_ShowsThreeAndOverflowOne()
    {
        VariantResponse[] variants =
        [
            Variant(s_productId, wood: Wood(s_walnut)),
            Variant(s_productId, wood: Wood(s_maple)),
            Variant(s_productId, wood: Wood(s_hickory)),
            Variant(s_productId, wood: Wood(s_cherry)),
        ];

        ProductDetail detail = ProductDetails.Build(variants, s_species, includeArchived: false)[s_productId];

        Assert.Equal(["Cherry", "Hickory", "Maple"], WoodNames(detail));
        Assert.Equal(1, detail.Wood.OverflowCount);
    }

    [Fact]
    public void Build_NoWoodFound_ShowsNoPill()
    {
        VariantResponse[] variants = [Variant(s_productId, 45m, name: "Large / Oiled")];

        ProductDetail detail = ProductDetails.Build(variants, s_species, includeArchived: false)[s_productId];

        Assert.Empty(detail.Wood.Visible);
        Assert.Equal(0, detail.Wood.OverflowCount);
    }

    [Fact]
    public void Build_SeveralProducts_KeepsVariantsApart()
    {
        Guid otherProductId = Guid.NewGuid();
        VariantResponse[] variants =
        [
            Variant(s_productId, 45m, wood: Wood(s_cherry)),
            Variant(otherProductId, 20m, wood: Wood(s_walnut)),
        ];

        IReadOnlyDictionary<Guid, ProductDetail> details = ProductDetails.Build(variants, s_species, includeArchived: false);

        Assert.Equal(["Cherry"], WoodNames(details[s_productId]));
        Assert.Equal("1 variant · $20", details[otherProductId].VariantSummary);
        Assert.Equal(["Walnut"], WoodNames(details[otherProductId]));
    }
}
