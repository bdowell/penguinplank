using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Example tests for the name-derived wood badges (requirements 2.15 to 2.19).</summary>
public sealed class WoodBadgeFallbackTests
{
    private static readonly Guid s_cherry = Guid.Parse("00000000-0000-0000-0000-000000000011");
    private static readonly Guid s_hardMaple = Guid.Parse("00000000-0000-0000-0000-000000000012");
    private static readonly Guid s_hickory = Guid.Parse("00000000-0000-0000-0000-000000000013");
    private static readonly Guid s_walnutFas = Guid.Parse("00000000-0000-0000-0000-000000000014");
    private static readonly Guid s_walnutPremium = Guid.Parse("00000000-0000-0000-0000-000000000015");
    private static readonly Guid s_purpleheart = Guid.Parse("00000000-0000-0000-0000-000000000016");

    private static readonly IReadOnlyDictionary<Guid, WoodSpeciesName> s_devLookup = Names(
        (s_cherry, "Cherry (4/4)"),
        (s_hardMaple, "Hard Maple (4/4)"),
        (s_hickory, "Hickory (4/4)"),
        (s_walnutFas, "Walnut (4/4 FAS)"),
        (s_walnutPremium, "Walnut (4/4 Premium)"),
        (s_purpleheart, "Purpleheart"));

    private static Dictionary<Guid, WoodSpeciesName> Names(params (Guid Id, string Name)[] species)
    {
        return species.ToDictionary(s => s.Id, s => new WoodSpeciesName(s.Id, s.Name, false));
    }

    private static List<string> NamesOf(WoodBadgeSet set)
    {
        return set.Visible.Select(b => b.Name).ToList();
    }

    private static WoodBadgeSet Derive(string? variantName, IReadOnlyDictionary<Guid, WoodSpeciesName>? lookup = null)
    {
        return WoodBadgeBuilder.Build([], lookup ?? s_devLookup, variantName);
    }

    [Fact]
    public void Build_CompositionYieldsBadge_WinsOverTheName()
    {
        var composition = new[] { new WoodComponentContract { WoodSpeciesId = s_hickory, Proportion = 100m } };

        WoodBadgeSet set = WoodBadgeBuilder.Build(composition, s_devLookup, "Small / Cherry");

        WoodBadge badge = Assert.Single(set.Visible);
        Assert.Equal("Hickory (4/4)", badge.Name);
        Assert.Equal(s_hickory, badge.SpeciesId);
    }

    [Fact]
    public void Build_CompositionResolvesToNoName_FallsBackToTheName()
    {
        var composition = new[] { new WoodComponentContract { WoodSpeciesId = Guid.NewGuid(), Proportion = 100m } };

        WoodBadgeSet set = WoodBadgeBuilder.Build(composition, s_devLookup, "Small / Cherry");

        Assert.Equal(["Cherry"], NamesOf(set));
    }

    [Fact]
    public void Build_NoNameArgument_BehavesAsBefore()
    {
        WoodBadgeSet set = WoodBadgeBuilder.Build([], s_devLookup);

        Assert.Empty(set.Visible);
    }

    [Theory]
    [InlineData("Small / Cherry", "Cherry", WoodTintKey.Cherry)]
    [InlineData("Large walnut", "Walnut", WoodTintKey.Walnut)]
    [InlineData("Hard Maple (4/4)", "Maple", WoodTintKey.Maple)]
    [InlineData("MAPLE-board", "Maple", WoodTintKey.Maple)]
    [InlineData("12 in, Hickory", "Hickory", WoodTintKey.Neutral)]
    [InlineData("Purpleheart top", "Purpleheart", WoodTintKey.Neutral)]
    public void Build_NameWithSpeciesWord_ShowsTitleCasedBadgeWithTint(string name, string expectedName, WoodTintKey expectedTint)
    {
        WoodBadge badge = Assert.Single(Derive(name).Visible);

        Assert.Equal(expectedName, badge.Name);
        Assert.Equal(expectedTint, badge.Tint);
    }

    [Fact]
    public void Build_HickoryWithoutLookup_ShowsNoBadge()
    {
        WoodBadgeSet set = Derive("Small / Hickory", new Dictionary<Guid, WoodSpeciesName>());

        Assert.Empty(set.Visible);
    }

    [Fact]
    public void Build_EmptyLookup_StillUsesTheFixedWords()
    {
        WoodBadgeSet set = Derive("Cherry and Walnut and Maple", new Dictionary<Guid, WoodSpeciesName>());

        Assert.Equal(["Cherry", "Walnut", "Maple"], NamesOf(set));
        Assert.All(set.Visible, badge => Assert.Equal(Guid.Empty, badge.SpeciesId));
    }

    [Theory]
    [InlineData("Cherrywood")]
    [InlineData("Unwalnuts")]
    [InlineData("Small / Large")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Build_NoWholeSpeciesWord_ShowsNoBadge(string? name)
    {
        Assert.Empty(Derive(name).Visible);
    }

    [Fact]
    public void Build_RepeatedWord_ShowsOneBadge()
    {
        WoodBadgeSet set = Derive("Cherry Cherry cherry");

        Assert.Equal(["Cherry"], NamesOf(set));
    }

    [Fact]
    public void Build_SeveralWords_AreOrderedByPositionInTheName()
    {
        WoodBadgeSet set = Derive("Maple / Hickory / Cherry");

        Assert.Equal(["Maple", "Hickory", "Cherry"], NamesOf(set));
    }

    [Fact]
    public void Build_MoreThanThreeWords_ShowsThreeAndCountsOverflow()
    {
        WoodBadgeSet set = Derive("Cherry Walnut Maple Hickory");

        Assert.Equal(["Cherry", "Walnut", "Maple"], NamesOf(set));
        Assert.Equal(1, set.OverflowCount);
    }

    [Fact]
    public void Build_UniqueLookupSpecies_UsesItsIdentifier()
    {
        Assert.Equal(s_hickory, Assert.Single(Derive("Hickory tray").Visible).SpeciesId);
        Assert.Equal(s_hardMaple, Assert.Single(Derive("Maple tray").Visible).SpeciesId);
        Assert.Equal(s_cherry, Assert.Single(Derive("Cherry tray").Visible).SpeciesId);
    }

    [Fact]
    public void Build_AmbiguousLookupSpecies_UsesAnEmptyIdentifier()
    {
        WoodBadge badge = Assert.Single(Derive("Walnut tray").Visible);

        Assert.Equal(Guid.Empty, badge.SpeciesId);
        Assert.Equal(WoodTintKey.Walnut, badge.Tint);
    }
}
