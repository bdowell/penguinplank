using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class WoodBadgeBuilderTests
{
    private static readonly Guid s_cherry = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid s_walnut = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid s_maple = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly Guid s_oak = Guid.Parse("00000000-0000-0000-0000-000000000004");

    private static Dictionary<Guid, WoodSpeciesName> Names(params (Guid Id, string Name)[] species)
    {
        return species.ToDictionary(s => s.Id, s => new WoodSpeciesName(s.Id, s.Name, false));
    }

    private static List<string> NamesOf(WoodBadgeSet set)
    {
        return set.Visible.Select(b => b.Name).ToList();
    }

    private static WoodComponentContract Part(Guid id, decimal? proportion)
    {
        return new WoodComponentContract { WoodSpeciesId = id, Proportion = proportion };
    }

    [Fact]
    public void Build_NoWood_ReturnsEmptySet()
    {
        WoodBadgeSet set = WoodBadgeBuilder.Build([], Names((s_cherry, "Cherry")));

        Assert.Empty(set.Visible);
        Assert.Equal(0, set.OverflowCount);
    }

    [Fact]
    public void Build_FourSpecies_ShowsThreeAndCountsOverflow()
    {
        var names = Names((s_cherry, "Cherry"), (s_walnut, "Walnut"), (s_maple, "Maple"), (s_oak, "Oak"));

        WoodBadgeSet set = WoodBadgeBuilder.Build(
            [Part(s_cherry, 10), Part(s_walnut, 40), Part(s_maple, 30), Part(s_oak, 20)],
            names);

        Assert.Equal(["Walnut", "Maple", "Oak"], NamesOf(set));
        Assert.Equal(1, set.OverflowCount);
    }

    [Fact]
    public void Build_NullProportion_SortsLast()
    {
        var names = Names((s_cherry, "Cherry"), (s_walnut, "Walnut"), (s_maple, "Maple"));

        WoodBadgeSet set = WoodBadgeBuilder.Build(
            [Part(s_cherry, null), Part(s_walnut, 0m), Part(s_maple, 5)],
            names);

        Assert.Equal(["Maple", "Walnut", "Cherry"], NamesOf(set));
    }

    [Fact]
    public void Build_BlackWalnut_UsesWalnutTint()
    {
        WoodBadgeSet set = WoodBadgeBuilder.Build([Part(s_walnut, 100)], Names((s_walnut, "Black Walnut")));

        Assert.Equal(WoodTintKey.Walnut, Assert.Single(set.Visible).Tint);
    }

    [Fact]
    public void Build_UnknownSpecies_UsesNeutralTint()
    {
        WoodBadgeSet set = WoodBadgeBuilder.Build([Part(s_oak, 100)], Names((s_oak, "White Oak")));

        Assert.Equal(WoodTintKey.Neutral, Assert.Single(set.Visible).Tint);
    }

    [Theory]
    [InlineData("CHERRY", WoodTintKey.Cherry)]
    [InlineData("hard MAPLE", WoodTintKey.Maple)]
    [InlineData("walnut/oak", WoodTintKey.Walnut)]
    [InlineData("Maple-Birch", WoodTintKey.Maple)]
    [InlineData("Wild Cherry (Black)", WoodTintKey.Cherry)]
    [InlineData("Cherrywood", WoodTintKey.Neutral)]
    public void For_MixedCasingAndPunctuation_MatchesWholeWords(string name, WoodTintKey expected)
    {
        Assert.Equal(expected, WoodTint.For(name));
    }

    [Fact]
    public void Build_SpeciesIdMissingFromNames_SkipsIt()
    {
        WoodBadgeSet set = WoodBadgeBuilder.Build(
            [Part(s_cherry, 70), Part(s_maple, 30)],
            Names((s_maple, "Maple")));

        Assert.Equal(s_maple, Assert.Single(set.Visible).SpeciesId);
        Assert.Equal(0, set.OverflowCount);
    }

    [Fact]
    public void Build_BlankName_SkipsIt()
    {
        WoodBadgeSet set = WoodBadgeBuilder.Build([Part(s_cherry, 70)], Names((s_cherry, "  ")));

        Assert.Empty(set.Visible);
    }

    [Fact]
    public void Build_DuplicateId_ProducesOneBadgeWithLargestProportion()
    {
        var names = Names((s_cherry, "Cherry"), (s_maple, "Maple"));

        WoodBadgeSet set = WoodBadgeBuilder.Build(
            [Part(s_cherry, 10), Part(s_maple, 30), Part(s_cherry, 50)],
            names);

        Assert.Equal(["Cherry", "Maple"], NamesOf(set));
        Assert.Equal(0, set.OverflowCount);
    }
}
