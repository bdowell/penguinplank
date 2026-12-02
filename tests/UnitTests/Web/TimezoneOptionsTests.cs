using PenguinPlank.Web.Markets;

namespace PenguinPlank.UnitTests.Web;

public sealed class TimezoneOptionsTests
{
    [Fact]
    public void Build_CommonGroupFirst_StartsWithTheDefaultTimezone()
    {
        IReadOnlyList<TimezoneOptionGroup> groups = TimezoneOptions.Build(["Europe/London"], currentId: null);

        Assert.Equal("United States", groups[0].Name);
        Assert.Equal(TimezoneOptions.DefaultTimezoneId, groups[0].Options[0].Id);
        Assert.Equal("America/Los_Angeles", TimezoneOptions.DefaultTimezoneId);
    }

    [Fact]
    public void Build_AvailableZones_ListsOthersSortedWithoutRepeatingCommonZones()
    {
        IReadOnlyList<TimezoneOptionGroup> groups = TimezoneOptions.Build(
            ["Europe/London", "America/Chicago", "Asia/Tokyo", "America/Los_Angeles", "Europe/London", " "],
            currentId: null);

        TimezoneOptionGroup others = groups[1];
        Assert.Equal(["Asia/Tokyo", "Europe/London"], others.Options.Select(option => option.Id));
        string[] allIds = [.. groups.SelectMany(group => group.Options).Select(option => option.Id)];
        Assert.Equal(allIds.Length, allIds.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Build_CurrentValueNotInRuntimeList_IsStillOffered()
    {
        IReadOnlyList<TimezoneOptionGroup> groups = TimezoneOptions.Build([], currentId: "Europe/Lisbon");

        Assert.Contains(groups.SelectMany(group => group.Options), option => option.Id == "Europe/Lisbon");
    }

    [Fact]
    public void Build_NoRuntimeZones_StillOffersTheCommonGroup()
    {
        IReadOnlyList<TimezoneOptionGroup> groups = TimezoneOptions.Build([], currentId: null);

        TimezoneOptionGroup group = Assert.Single(groups);
        Assert.Contains(group.Options, option => option.Id == "America/New_York");
    }

    [Fact]
    public void Build_UnderscoresInIds_AreShownAsSpaces()
    {
        IReadOnlyList<TimezoneOptionGroup> groups = TimezoneOptions.Build(["America/Port_of_Spain"], currentId: null);

        Assert.Equal("America/Port of Spain", groups[1].Options.Single().Label);
    }
}
