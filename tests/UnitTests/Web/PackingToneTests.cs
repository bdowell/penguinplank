using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.UnitTests.Web;

public sealed class PackingToneTests
{
    [Fact]
    public void ForQuantity_Equipment_ReturnsNull()
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Item("Equipment", planned: 2, actual: 0));

        Assert.Null(badge);
    }

    [Fact]
    public void ForQuantity_ProductWithUnitsLeft_ReturnsWarningWithRemaining()
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Item("Product", planned: 5, actual: 2));

        Assert.Equal(new StatusBadgeModel("3 left to pack", Tone.Warning), badge);
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(4, 6)]
    public void ForQuantity_ProductNothingLeft_ReturnsFullyPacked(int planned, int actual)
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Item("Product", planned, actual));

        Assert.Equal(new StatusBadgeModel("Fully packed", Tone.Success), badge);
    }

    [Fact]
    public void ForQuantity_ConsumableWithUnitsLeft_ReturnsWarningWithRemaining()
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Item("Consumable", planned: 10, actual: 9));

        Assert.Equal(new StatusBadgeModel("1 left to pack", Tone.Warning), badge);
    }

    [Fact]
    public void ForQuantity_ListLineEquipment_ReturnsNull()
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Line("Equipment", planned: 1, packed: 0));

        Assert.Null(badge);
    }

    [Fact]
    public void ForQuantity_ListLineWithUnitsLeft_ReturnsWarningFromPackedQuantity()
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Line("Product", planned: 10, packed: 2));

        Assert.Equal(new StatusBadgeModel("8 left to pack", Tone.Warning), badge);
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(5, 7)]
    public void ForQuantity_ListLineNothingLeft_ReturnsFullyPacked(int planned, int packed)
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Line("Consumable", planned, packed));

        Assert.Equal(new StatusBadgeModel("Fully packed", Tone.Success), badge);
    }

    [Fact]
    public void ForProblems_LineWithoutProblems_ReturnsEmpty()
    {
        IReadOnlyList<StatusBadgeModel> badges = PackingTone.ForProblems(Line("Product", planned: 4, packed: 4));

        Assert.Empty(badges);
    }

    [Fact]
    public void ForProblems_Shortage_ReturnsDangerWithShortQuantity()
    {
        PackingListLineResponse line = Line("Product", planned: 10, packed: 10) with { ShortageQuantity = 4 };

        IReadOnlyList<StatusBadgeModel> badges = PackingTone.ForProblems(line);

        Assert.Equal([new StatusBadgeModel("Short 4", Tone.Danger)], badges);
    }

    [Fact]
    public void ForProblems_MissingEquipment_ReturnsDanger()
    {
        PackingListLineResponse line = Line("Equipment", planned: 1, packed: 0) with { IsMissingEquipment = true };

        IReadOnlyList<StatusBadgeModel> badges = PackingTone.ForProblems(line);

        Assert.Equal([new StatusBadgeModel("Missing equipment", Tone.Danger)], badges);
    }

    [Fact]
    public void ForProblems_UnfinishedProduct_ReturnsWarning()
    {
        PackingListLineResponse line = Line("Product", planned: 10, packed: 2) with { IsUnfinishedProduct = true };

        IReadOnlyList<StatusBadgeModel> badges = PackingTone.ForProblems(line);

        Assert.Equal([new StatusBadgeModel("Unfinished", Tone.Warning)], badges);
    }

    [Fact]
    public void ForProblems_EveryProblem_ReturnsBadgesInDescribeProblemsOrder()
    {
        PackingListLineResponse line = Line("Product", planned: 10, packed: 2) with
        {
            ShortageQuantity = 1,
            IsMissingEquipment = true,
            IsUnfinishedProduct = true,
        };

        IReadOnlyList<StatusBadgeModel> badges = PackingTone.ForProblems(line);

        Assert.Equal(["Short 1", "Missing equipment", "Unfinished"], badges.Select(badge => badge.Text));
    }

    private static PackingListLineResponse Line(string kind, int planned, int packed) => new()
    {
        ItemId = Guid.NewGuid(),
        Kind = kind,
        PlannedQuantity = planned,
        AllocatedQuantity = 0,
        PackedQuantity = packed,
        IsChecked = false,
        ShortageQuantity = 0,
        IsMissingEquipment = false,
        IsUnfinishedProduct = false,
    };

    private static EventPackingItemResponse Item(string kind, int planned, int actual) => new()
    {
        ItemId = Guid.NewGuid(),
        Kind = kind,
        PlannedQuantity = planned,
        ActualQuantity = actual,
        IsChecked = false,
        ETag = "\"1\"",
    };
}
